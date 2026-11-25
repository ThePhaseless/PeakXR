using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Interact;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PeakXR.Sandbox;

/// <summary>Scripted-hand steps for how a held item sits in the hand and aims: the launchers no use.* step holds,
/// and an item held past the arm's reach.</summary>
internal sealed partial class SelfTestRunner
{
    IEnumerator HoldAimSteps()
    {
        // The AntiZooka is a two-handed tool: the step fires it from one hand, as the flat game allows.
        var twoHands = InteractConfig.Instance.RequireTwoHandsEntry;
        bool required = twoHands != null && twoHands.Value;
        if (twoHands != null)
            twoHands.Value = false;
        yield return ItemStep("vr.350-antizooka-barrel", "AntiZooka", 30f, BarrelHoldStep);
        if (twoHands != null)
            twoHands.Value = required;
        yield return ItemStep("vr.351-blowgun-barrel", "HealingDart", 40f, BarrelHoldStep);
        yield return ItemStep("vr.352-held-at-controller", "Flare", 20f, HeldAtControllerStep);
    }

    /// <summary>
    /// vr.350, vr.351 (#24, #25): a launcher no use.* step holds (the AntiZooka; the blowgun, HealingDart), given to the
    /// hand and aimed: with <c>Interaction.AimHoldAlignment</c> on its barrel lies along the hand's aim and its grip
    /// leaves the fist by at most <see cref="MaxGripTilt"/> (<see cref="CheckBarrelOnAim"/>). The AntiZooka then fires:
    /// holding the trigger through its use time spawns its prefab (Action_RaycastSpawnSomething.RunAction,
    /// Peak/Action_RaycastSpawnSomething.cs:35, from the hand in VR) within 1 m of the barrel's ray. The step needs only
    /// the spawn position, so the bubble goes at once: left to the hands teardown it engulfed the next steps.
    /// </summary>
    IEnumerator BarrelHoldStep(Item prefab)
    {
        var rig = VRRig.Instance;
        if (!VRSession.Active || rig == null)
        {
            stepSkip = "flat play";
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        HeadFrame(out var head, out var forward, out _);
        SetHand(left, head + forward * 0.45f + Vector3.down * 0.15f);
        var spawner = item.GetComponent<global::Peak.Action_RaycastSpawnSomething>();
        // A shot needs rock in range; the hold alone needs only an aim.
        yield return AimHeld(
            c,
            left,
            ShooterPitches,
            AllYaws,
            () =>
                spawner == null
                || (
                    HeldRay(rig, left, out var from, out var along)
                    && Physics.Raycast(
                        from,
                        along,
                        spawner.maxDistance,
                        HelperFunctions.terrainMapMask,
                        QueryTriggerInteraction.Ignore
                    )
                )
        );
        if (!aimFound)
        {
            Fail($"no aim found for the {item.name}");
            yield break;
        }
        if (!stepOk)
            yield break;
        if (spawner == null)
        {
            yield return BarrelCreepCheck(rig, item, left, head, forward);
            if (stepOk)
                yield return HoldAimDartCheck(c, rig, item, left);
            yield break;
        }
        string spawnName = spawner.prefabToSpawn.name + "(Clone)";
        var before = GameObject.Find(spawnName);
        HeldRay(rig, left, out var origin, out var ray);
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        GameObject shot = null;
        for (
            float end = Now + GameTiming.Budget(GameTiming.UseSeconds(item), 1f);
            Now < end && shot == null;

        )
        {
            yield return null;
            var found = GameObject.Find(spawnName);
            if (found != null && found != before)
                shot = found;
        }
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        bool fired = shot != null;
        Vector3 at = fired ? shot.transform.position : Vector3.zero;
        float off = fired ? Vector3.Cross(ray, at - origin).magnitude : -1f;
        if (fired)
            DespawnOne(shot);
        string note = F(
            $"{item.name}: {(fired ? $"{spawnName} {off:0.00} m off the barrel's ray" : "nothing spawned")}"
        );
        if (!fired)
            Fail("the AntiZooka did not fire: " + note);
        else if (off > 1f)
            Fail("the AntiZooka's shot left its barrel's line: " + note);
        else
            Note(note);
    }

    /// <summary>How far vr.351's dart clause turns the scripted head off the hand's aim, degrees.</summary>
    const float HoldAimDartHeadTurn = 30f;

    /// <summary>
    /// vr.351's dart clause (#214): the blowgun aimed at terrain in range, the head then turned
    /// <see cref="HoldAimDartHeadTurn"/> off that aim, and the trigger squeezed. FireDart (Action_RaycastDart.cs:37) casts
    /// from its muzzle along the camera forward (:43,47); interact.aim's DartFire (Interact/Aim/AimPatches.cs:327) swaps
    /// that forward to the held aim (<see cref="HeldRay"/>). RPC_DartImpact (:80) spawns the dart's VFX at the endpoint
    /// (:94): it must land within 0.5 m of the hand ray's terrain hit and more than 1 m from the head ray's.
    /// </summary>
    IEnumerator HoldAimDartCheck(Character c, VRRig rig, Item item, bool left)
    {
        var dart = item != null ? item.GetComponent<Action_RaycastDart>() : null;
        var cam = MainCamera.instance;
        if (dart == null || dart.spawnTransform == null || dart.dartVFX == null || cam == null)
        {
            Fail(
                "no Action_RaycastDart with a muzzle and a dart on the held item, or no MainCamera"
            );
            yield break;
        }
        var muzzle = dart.spawnTransform;
        yield return AimHeld(
            c,
            left,
            ShooterPitches,
            AllYaws,
            () =>
                HeldRay(rig, left, out _, out var along)
                && Physics.Raycast(
                    muzzle.position,
                    along,
                    dart.maxDistance,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
        );
        if (!aimFound)
        {
            Fail(F($"no aim with terrain within the dart's {dart.maxDistance:0} m"));
            yield break;
        }
        if (!stepOk)
            yield break;
        try
        {
            ScriptHead(
                VRInput.HeadPosition,
                Quaternion.AngleAxis(HoldAimDartHeadTurn, Vector3.up) * VRInput.HeadRotation
            );
            yield return Wait(0.5f);
            var from = muzzle.position;
            HeldRay(rig, left, out _, out var hand);
            var look = cam.transform.forward;
            if (
                !Physics.Raycast(
                    from,
                    hand,
                    out var handHit,
                    dart.maxDistance,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
            {
                Fail("the hand's aim lost its terrain once the head turned");
                yield break;
            }
            // The game's own fallback when the head ray meets nothing (Action_RaycastDart.cs:44-48).
            var headPoint = Physics.Raycast(
                from,
                look,
                out var headHit,
                dart.maxDistance,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
                ? headHit.point
                : from + look * dart.maxDistance;
            // Under 1.5 m apart, a dart on the hand's aim can land within 1 m of the head's point too.
            float apart = Vector3.Distance(handHit.point, headPoint);
            if (apart < 1.5f)
            {
                SetupSkip(F($"the hand's and the head's aim points are only {apart:0.00} m apart"));
                yield break;
            }
            // The shot can use the dart up and destroy the item.
            string itemName = item.name;
            string vfx = dart.dartVFX.name + "(Clone)";
            var before = HoldAimDartRoots(vfx);
            Script(left).TriggerTouch = true;
            Script(left).Trigger = 1f;
            GameObject shot = null;
            for (
                float end = Now + GameTiming.Budget(GameTiming.UseSeconds(item), 1f);
                Now < end && shot == null;

            )
            {
                yield return null;
                shot = HoldAimDartFresh(vfx, before);
            }
            Script(left).Trigger = 0f;
            Script(left).TriggerTouch = false;
            bool fired = shot != null;
            float offHand = fired ? Vector3.Distance(shot.transform.position, handHit.point) : -1f;
            float offHead = fired ? Vector3.Distance(shot.transform.position, headPoint) : -1f;
            if (fired)
                DespawnOne(shot);
            string note = F(
                $"{itemName} held along the aim; dart with the head {Vector3.Angle(look, hand):0} deg off the hand's aim: {(fired ? $"{vfx} {offHand:0.00} m from the hand ray's hit, {offHead:0.00} m from the head ray's" : "nothing landed")}"
            );
            if (!fired)
                Fail("the blowgun did not fire: " + note);
            else if (offHand > 0.5f || offHead <= 1f)
                Fail("the dart did not land along the hand's aim: " + note);
            else
                Note(note);
        }
        finally
        {
            ReleaseHead();
        }
    }

    /// <summary>The instance ids of the active scene's root objects named <paramref name="name"/> (a dart's VFX).</summary>
    static HashSet<int> HoldAimDartRoots(string name)
    {
        var ids = new HashSet<int>();
        foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            if (root.name == name)
                ids.Add(root.GetInstanceID());
        return ids;
    }

    /// <summary>A root object named <paramref name="name"/> not in <paramref name="before"/>; null when none.</summary>
    static GameObject HoldAimDartFresh(string name, HashSet<int> before)
    {
        foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            if (root.name == name && !before.Contains(root.GetInstanceID()))
                return root;
        return null;
    }

    /// <summary>Most the physics barrel may turn off the aim over <see cref="CreepSeconds"/> held past reach, degrees.</summary>
    const float MaxBarrelCreep = 3f;

    const float CreepSeconds = 5f;

    /// <summary>
    /// vr.351 (#23): the aimed item held out past the arm's reach (0.55 m ahead of the eyes, 0.1 m down) for
    /// <see cref="CreepSeconds"/>, the hand still: the physics barrel's angle off the aim pose must not move by more than
    /// <see cref="MaxBarrelCreep"/>. A weld anchor written every tick could rebuild the joint's rest rotation from
    /// where the item sagged, and the barrel crept.
    /// </summary>
    IEnumerator BarrelCreepCheck(VRRig rig, Item item, bool left, Vector3 head, Vector3 forward)
    {
        Script(left).Position = head + forward * 0.55f + Vector3.down * 0.1f;
        yield return Wait(1f);
        CheckBarrelOnAim(rig, left, "past reach, start");
        float start = BarrelOffAim(rig, item, left);
        yield return Wait(CreepSeconds);
        CheckBarrelOnAim(rig, left, "past reach, end");
        float end = BarrelOffAim(rig, item, left);
        string note = F(
            $"{(item != null ? item.name : "no item")} past reach: barrel {start:0.0} deg off the aim, {end:0.0} deg after {CreepSeconds:0} s"
        );
        if (start < 0f || end < 0f)
            Fail("the item left the hand past reach: " + note);
        else if (Mathf.Abs(end - start) > MaxBarrelCreep)
            Fail("the held barrel crept off the aim: " + note);
        else
            Plugin.Log.LogInfo("[selftest] " + note);
    }

    /// <summary>The physics item's barrel (its +Z, as the hold lays it) against the hand's aim pose, degrees; -1 when
    /// it is no longer held.</summary>
    static float BarrelOffAim(VRRig rig, Item item, bool left)
    {
        var aim = rig.Aim(left);
        return item == null || aim == null || item != Character.localCharacter.data.currentItem
            ? -1f
            : Vector3.Angle(item.transform.forward, aim.forward);
    }

    /// <summary>Most the drawn hand may sit off a held item's grip (m), as vr.244 judges it.</summary>
    const float DrawnGripTolerance = 0.04f;

    /// <summary>
    /// vr.352 (#23): a one-hand item held 0.5 m ahead of the eyes and 0.1 m down, past the arm's reach from the scout's
    /// low, set-back shoulder (about 0.79 m against 0.6 m): it must sit on its controller-held pose
    /// (<see cref="AvatarPoseDriver.HeldTarget"/>) within 4 cm, still in its weld, the drawn hand within
    /// <see cref="DrawnGripTolerance"/> of its grip, and no ghost hand may show for that hand. The item used to rest
    /// 0.12 m short of the controller, the ghost showing the rest.
    /// </summary>
    IEnumerator HeldAtControllerStep(Item prefab)
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        if (!VRSession.Active || driver == null)
        {
            stepSkip = "flat play or no pose driver";
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        HeadFrame(out var head, out var forward, out _);
        SetHand(left, head + forward * 0.5f + Vector3.down * 0.1f);
        yield return Wait(1.5f);
        float worst = 0f;
        float drawnOff = 0f;
        float ghost = 0f;
        bool released = false;
        var info = new ItemHoldInfo();
        if (item != null && !info.Bind(item))
        {
            Fail(
                $"no hold info for {item.name} (ItemHoldInfo.Bind failed): its grip, and the drawn hand on it, cannot be judged"
            );
            yield break;
        }
        for (float until = Now + 0.6f; Now < until; )
        {
            if (item != null && driver.HeldTarget(out var pos, out _))
                worst = Mathf.Max(worst, Vector3.Distance(item.transform.position, pos));
            // The hand as the player sees it, on the hold's grip as vr.244 judges it.
            if (item != null)
                drawnOff = Mathf.Max(
                    drawnOff,
                    Vector3.Distance(DrawnHandBone(c, left), HeldGripPoint(c, item, info, left))
                );
            ghost = Mathf.Max(ghost, ReachGhost.Alpha(left));
            released |= driver.HeldReleased;
            yield return null;
        }
        driver.ReachGap(left, out float gap);
        string note = F(
            $"{(item != null ? item.name : "no item")} {worst:0.000} m off its controller-held pose at most, the drawn hand {drawnOff:0.000} m off its grip, ghost {ghost:0.00}, weld released {released}, the drawn arm's reach gap {gap:0.00} m"
        );
        if (item == null || worst > 0.04f)
            // The gate's reading says whether the weld held the item back (#206's probe) or it only lagged.
            Fail($"the held item sits off its controller: {note}; {driver.WeldWhy()}");
        else if (!(drawnOff <= DrawnGripTolerance))
            Fail("the drawn hand is off the held item's grip: " + note);
        else if (ghost > 0f)
            Fail("a ghost hand showed for a held item the drawn arm reaches: " + note);
        else if (released)
            Fail("the weld let go of an item held still: " + note);
        else
            Note(note);
    }
}
