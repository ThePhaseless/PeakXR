using System.Collections;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Inventory;
using PeakXR.Rig;
using PeakXR.UI.Wheels;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// Issue #71 steps: with an Apple in one hand, the other hand points at a backpack on the ground and pulls its
/// trigger (<see cref="PackStash"/>'s point to open). vr.430 opens and stashes, vr.431 cancels, vr.432 refuses (far,
/// full, an item packs refuse), vr.433 keeps the held item's secondary use when the pull did not start on an armed
/// pick. vr.434 (a friend's worn pack) is an MpStep in <c>SelfTestRunner.MpTest.cs</c>.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The ground pack <see cref="PointSetup"/> spawned, the free hand, and the given Apple's prefab.</summary>
    Backpack pointPack;
    bool pointFree;
    Item pointApple;

    /// <summary>The last <see cref="SpawnPointPack"/>'s pack, null when it failed.</summary>
    Backpack spawnedPack;

    /// <summary>Level distance (m) from the eye of the near pack, within the 2 m reach from the eye, and the far one.</summary>
    const float PointNear = 1f;
    const float PointFar = 3f;
    const float PointBeside = 1.6f;

    /// <summary>Seen on any frame since the last clear: the held item's secondary use, an open backpack wheel.</summary>
    bool pointSawSecondary,
        pointSawWheel;

    void PointWatch()
    {
        var c = Character.localCharacter;
        var held = HeldItem();
        pointSawSecondary |=
            c.input.useSecondaryIsPressed || (held != null && held.isUsingSecondary);
        pointSawWheel |= c.data.usingBackpackWheel;
    }

    IEnumerator PointWait(float seconds)
    {
        for (float end = Now + seconds; Now < end; )
        {
            PointWatch();
            yield return null;
        }
    }

    static Item BackpackPrefab()
    {
        foreach (var it in SandboxActions.Items)
        {
            if (it is Backpack b && b.backpackType == BackpackSlot.BackpackType.Backpack)
                return it;
        }
        return null;
    }

    /// <summary>A Backpack set on the ground <paramref name="outward"/> m (level) from the eye, <paramref name="yaw"/>
    /// degrees off the view, and left to settle; <see cref="spawnedPack"/>.</summary>
    IEnumerator SpawnPointPack(float outward, float yaw)
    {
        spawnedPack = null;
        var head = VRRig.Instance.Head;
        var ahead = head.position + Quaternion.Euler(0f, yaw, 0f) * Flat(head.forward) * outward;
        float feet = TrackedFloorY();
        var spot =
            Terrain(new Vector3(ahead.x, feet + 0.6f, ahead.z), Vector3.down, 1.2f, out var g)
            && Mathf.Abs(g.point.y - feet) <= 0.3f
                ? g.point + Vector3.up * PropDrop
                : new Vector3(ahead.x, feet + PropDrop, ahead.z);
        if (!SandboxActions.SpawnItemAt(BackpackPrefab(), spot))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        spawned.Add(SandboxActions.LastSpawned);
        spawnedPack = SandboxActions.LastSpawned.GetComponent<Backpack>();
        yield return Wait(0.8f);
    }

    /// <summary>Headings (degrees off the view) <see cref="SpawnFarPack"/> tries: all well off the near pack, ahead.</summary>
    static readonly float[] PointFarYaws = { 35f, -35f, 60f, -60f, 90f, -90f, 120f, -120f };

    /// <summary>Colliders <see cref="SpawnFarPack"/>'s obstacle box found; the first names the blocker.</summary>
    static readonly Collider[] farPackHits = new Collider[4];

    /// <summary>
    /// A pack <see cref="PointFar"/> out, on a Map-layer shelf at the higher of the feet and the ground at the spot,
    /// under no obstacle and in plain view of the head and the eye, past <see cref="PackDrop.PointReach"/> and inside
    /// <see cref="PackDrop.PointSearch"/> once it has settled; <see cref="spawnedPack"/>. Where the ground falls away
    /// the shelf holds it level with the feet: on low ground it rolled or lay low, and an aim on it 52 degrees down had
    /// the near pack in its hold angle and the far one past the search (#144). Where sand rises it sits on the sand, and
    /// obstacles are tested 0.2-1.0 m above that height: vr.430/432 rejected open beach whose sand rose into a box
    /// tested from the feet. Each rejected heading names its cause (no ground, ground too high, the collider at the
    /// spot, or what the head's or eye's line of sight hits). The shelf goes when the step's <see cref="Restoring"/> runs.
    /// </summary>
    IEnumerator SpawnFarPack()
    {
        spawnedPack = null;
        var c = Character.localCharacter;
        var head = VRRig.Instance.Head;
        float feet = TrackedFloorY();
        string tried = "";
        foreach (float yaw in PointFarYaws)
        {
            var ahead =
                head.position + Quaternion.Euler(0f, yaw, 0f) * Flat(head.forward) * PointFar;
            if (
                !Physics.Raycast(
                    new Vector3(ahead.x, feet + 2f, ahead.z),
                    Vector3.down,
                    out var g,
                    4f,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
            {
                tried += F($"{yaw:0} deg: no ground; ");
                continue;
            }
            float dy = g.point.y - feet;
            if (dy > 0.6f)
            {
                tried += F($"{yaw:0} deg: ground {dy:+0.00} m over the floor; ");
                continue;
            }
            var on = new Vector3(ahead.x, Mathf.Max(feet, g.point.y), ahead.z);
            var top = on + Vector3.up * PackStash.PackTopRise;
            // 0.2-1.0 m above the spot: sand rising under the pack's footprint is not an obstacle.
            if (
                Physics.OverlapBoxNonAlloc(
                    on + Vector3.up * 0.6f,
                    new Vector3(0.3f, 0.4f, 0.3f),
                    farPackHits,
                    Quaternion.identity,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                ) > 0
            )
            {
                tried += F($"{yaw:0} deg: {farPackHits[0].name} at the spot; ");
                continue;
            }
            if (
                Physics.Linecast(
                    c.Head,
                    top,
                    out var los,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
            {
                tried += F($"{yaw:0} deg: line of sight from head hits {los.collider.name}; ");
                continue;
            }
            if (
                Physics.Linecast(
                    head.position,
                    top,
                    out los,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
            {
                tried += F($"{yaw:0} deg: line of sight from eye hits {los.collider.name}; ");
                continue;
            }
            var shelf = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shelf.name = "PeakXR_TestPackShelf";
            shelf.layer = LayerMask.NameToLayer("Map");
            shelf.transform.SetPositionAndRotation(on + Vector3.down * 0.05f, Quaternion.identity);
            shelf.transform.localScale = new Vector3(0.9f, 0.1f, 0.9f);
            OnRestore(() =>
            {
                if (shelf != null)
                    Destroy(shelf);
            });
            Physics.SyncTransforms();
            if (!SandboxActions.SpawnItemAt(BackpackPrefab(), on + Vector3.up * PropDrop))
            {
                Fail(SandboxActions.LastMessage);
                yield break;
            }
            spawned.Add(SandboxActions.LastSpawned);
            var pack = SandboxActions.LastSpawned.GetComponent<Backpack>();
            yield return Wait(0.8f);
            float away = pack != null ? Vector3.Distance(c.Head, pack.Center()) : -1f;
            if (away > PackDrop.PointReach + 0.1f && away < PackDrop.PointSearch - 0.1f)
            {
                spawnedPack = pack;
                yield break;
            }
            tried += F($"{yaw:0} deg: settled {away:0.00} m from the eye; ");
            Destroy(shelf);
        }
        Fail("setup: no open place for the far pack: " + tried);
    }

    /// <summary>Open ground ahead, a pack <see cref="PointNear"/> out, an Apple in hand with its grip closed.</summary>
    IEnumerator PointSetup()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        pointPack = null;
        if (!InventoryConfig.Instance.PointToOpenPack || !BodyInventory.Instance.Valid)
        {
            stepSkip = "Inventory.PointToOpenPack or Inventory.BodySlots is off";
            yield break;
        }
        pointApple = FindItem(SandboxActions.Items, AppleFragment);
        if (BackpackPrefab() == null || pointApple == null)
        {
            Fail("needs a Backpack and an Apple item");
            yield break;
        }
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no open ground to drop the pack on in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.5f);
        yield return SpawnPointPack(PointNear, 0f);
        if (!stepOk)
            yield break;
        yield return GiveAndHold(pointApple);
        if (!stepOk)
            yield break;
        pointPack = spawnedPack;
        pointFree = !LocalHold.ItemInLeftHand;
        yield return GripTo(!pointFree, 1f, 0.1f);
        pointSawSecondary = pointSawWheel = false;
    }

    /// <summary>The scripted hand on the eye's line to <paramref name="world"/>, turned <paramref name="offYaw"/>
    /// degrees about the eye, so it aims along that line (a scripted hand aims along its fingers).</summary>
    void PointAt(bool left, Vector3 world, float offYaw = 0f)
    {
        var head = VRInput.HeadPosition;
        var to = VRRig.Instance.Origin.InverseTransformPoint(world) - head;
        SetHand(left, head + Quaternion.Euler(0f, offYaw, 0f) * to.normalized * 0.55f);
    }

    static int HandIndex(bool left) => left ? 0 : 1;

    /// <summary>The free hand's pick is <paramref name="pack"/> with <paramref name="verdict"/>.</summary>
    static bool Points(bool left, Object pack, DenyReason verdict)
    {
        var s = PackStash.Instance;
        return s.PointHand == HandIndex(left)
            && ReferenceEquals(s.PointPack, pack)
            && s.PointVerdict == verdict;
    }

    static string PointState()
    {
        var s = PackStash.Instance;
        return $"point hand {s.PointHand}, pack {(s.PointPack != null ? s.PointPack.name : "none")}, verdict {s.PointVerdict}, holding hand over a pack {s.Over}";
    }

    /// <summary>The near pack's distance from the view, where the step placed it, and from the body's head, where the
    /// pick measures its reach (PackStash.cs:314): inside the band the body stands up to 0.15 m off the view
    /// (vr.430: OutOfReach on the near pack).</summary>
    string NearPackReach()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (pointPack == null || c == null || rig == null)
            return "";
        var near = pointPack.Center();
        var off = RigDriver.HeadOffBody;
        return F(
            $"; near pack {Vector3.Distance(rig.Head.position, near):0.00} m from the view, {Vector3.Distance(c.Head, near):0.00} m from the body's head (reach {PackDrop.PointReach:0.00}), body {new Vector2(off.x, off.z).magnitude:0.000} m off the view"
        );
    }

    /// <summary>The hovered slice is a pocket, not Wear or jetpack fuel. A pocket's <c>isStashSlice</c> stays false:
    /// <c>stashSlice</c> belongs to <c>InitStashSlot</c>, which <c>BackpackWheel.InitWheel</c> never calls
    /// (BackpackWheel.cs:29-71); an empty pocket hovered with an item in hand is chosen through the item-slot path
    /// (:219-240) and <c>Choose</c> stashes into it (:148-151). Issue #71, run 12: vr.430 waited for isStashSlice.
    /// The pocket must be empty: <c>Choose</c> hands a filled pocket's item to the player instead (:144-147; MP run 16,
    /// #100: vr.434 chose the pocket vr.330 had filled, and A took that TrailMix out instead of stashing its own).</summary>
    static bool PocketChosen(BackpackWheel w) =>
        w.chosenSlice.IsSome
        && !w.chosenSlice.Value.isBackpackWear
        && !w.chosenSlice.Value.isJetpackFuelSlice
        && w.chosenSlice.Value.backpackReference.GetData()
            .itemSlots[w.chosenSlice.Value.slotID]
            .IsEmpty();

    static int PackItems(Backpack pack, ushort itemID)
    {
        int n = 0;
        foreach (var s in pack.GetData<BackpackData>(DataEntryKey.BackpackData).itemSlots)
        {
            if (s != null && !s.IsEmpty() && s.prefab.itemID == itemID)
                n++;
        }
        return n;
    }

    /// <summary>Points at the near pack until it arms with nothing refusing, then pulls: the wheel must open on the
    /// free hand without the secondary use. Fails the step otherwise.</summary>
    IEnumerator PointOpen()
    {
        var c = Character.localCharacter;
        bool free = pointFree;
        PointAt(free, pointPack.Center());
        yield return Until(
            () => Points(free, pointPack, DenyReason.None),
            1f,
            "the pack pointed at did not arm"
        );
        if (!stepOk)
        {
            stepNote = PointState();
            yield break;
        }
        pointSawSecondary = pointSawWheel = false;
        Script(free).Trigger = 1f;
        yield return Until(
            () =>
            {
                PointWatch();
                return c.data.usingBackpackWheel;
            },
            0.5f,
            "the trigger did not open the pack's wheel"
        );
        if (!stepOk)
            yield break;
        // RadialWheels places it in LateUpdate.
        yield return PointWait(0.1f);
        var rig = VRRig.Instance;
        if (BodyInventory.Instance.WheelHand != HandIndex(free))
            Fail(
                $"the wheel is held by hand {BodyInventory.Instance.WheelHand}, not the trigger's"
            );
        else if (PhysicalInteraction.WheelHeld)
            Fail("a grip latch holds the wheel open");
        else if (
            !RadialWheels.TryDrawnCentre(GUIManager.instance.backpackWheel, out var centre)
            || (Vector3.Dot(centre - rig.Head.position, rig.Head.right) < 0f) != free
        )
            Fail("the wheel is not drawn on the trigger hand's side");
        else if (pointSawSecondary)
            Fail("the pull ran the held item's secondary use");
    }

    /// <summary>Moves the holding hand past the wheel deadzone with its grip closed: it must pick no pocket.</summary>
    IEnumerator PointHolderMoves()
    {
        bool holder = !pointFree;
        yield return MoveTrack(holder, Script(holder).Position + Vector3.up * 0.15f, 0.2f);
        yield return PointWait(0.2f);
        var wheel = GUIManager.instance.backpackWheel;
        if (wheel.chosenSlice.IsSome)
            Fail("the holding hand picked a pocket of the wheel");
    }

    /// <summary>Speed (m/s) of the pack <see cref="PackRest"/> last watched, on its last frame.</summary>
    float packRestSpeed;

    /// <summary>Waits until <paramref name="pack"/> has moved under 0.02 m/s for 0.3 s, at most
    /// <paramref name="most"/> s; <see cref="packRestSpeed"/>. A spawn's 0.8 s wait does not test that it stopped.</summary>
    IEnumerator PackRest(Item pack, float most)
    {
        float still = 0f;
        for (float t0 = Now, last = Now; pack != null && pack.rig != null && Now - t0 < most; )
        {
            packRestSpeed = pack.rig.linearVelocity.magnitude;
            still = packRestSpeed < 0.02f ? still + (Now - last) : 0f;
            if (still >= 0.3f)
                yield break;
            last = Now;
            yield return null;
        }
    }

    /// <summary>The laser rule (vr.430): a pack beside and past the near one. With the near pack picked, aimed straight
    /// at the beside one the ray hits it and it must take the pick. Sets <see cref="stepNote"/>; the check is reported,
    /// not failed, when the rig cannot pose it (the ray hits something else, or the near pack is not inside the hold
    /// angle). The beside pack spawns <see cref="PointBeside"/> out: at 1 m and 14 degrees it landed 0.24 m from the
    /// near pack, inside its collider, and threw it, so the near pack never held still to be picked (#179). Both packs
    /// are timed from rest (<see cref="PackRest"/>). A near pack that moved over 0.1 m fails the setup, with its speed
    /// before the spawn (settling) and the beside pack's distance (a shove), unless it rests nearer the eye than the
    /// beside pack: the check aims at its current centre, so the move goes at the front of the note.</summary>
    IEnumerator PointRayWins(bool free)
    {
        string setupNote = "";
        yield return PackRest(pointPack, 3f);
        float nearSpeed = packRestSpeed;
        var nearAt = pointPack.transform.position;
        yield return SpawnPointPack(PointBeside, 10f);
        if (!stepOk)
            yield break;
        var beside = spawnedPack;
        yield return PackRest(beside, 3f);
        yield return PackRest(pointPack, 3f);
        float shoved = Vector3.Distance(nearAt, pointPack.transform.position);
        if (shoved > 0.1f)
        {
            var eye = VRRig.Instance.Head.position;
            string why = F(
                $"the near pack moved {shoved:0.00} m: {nearSpeed:0.00} m/s before the spawn (settling when over 0.02), the beside pack {Vector3.Distance(beside.transform.position, pointPack.transform.position):0.00} m from it (a shove when under 0.5)"
            );
            if (
                packRestSpeed < 0.02f
                && Vector3.Distance(eye, pointPack.transform.position)
                    < Vector3.Distance(eye, beside.transform.position)
            )
                setupNote = why + "; ";
            else
            {
                Fail("setup: " + why);
                yield break;
            }
        }
        var s = PackStash.Instance;
        PointAt(free, pointPack.Center());
        yield return Until(
            () => s.PointHand == HandIndex(free) && ReferenceEquals(s.PointPack, pointPack),
            1f,
            "the near pack aimed at was not the pick"
        );
        if (!stepOk)
        {
            stepNote = setupNote + PointState() + NearPackReach();
            yield break;
        }
        PointAt(free, beside.Center());
        // The rig poses the aim in LateUpdate (RigDriver.UpdateHands) from the next sample, after this coroutine
        // resumes: one frame read the old aim still on the near pack (run 12: "near pack 2 deg off").
        for (int f = 0; f < 3; f++)
            yield return null;
        var aim = VRRig.Instance.Aim(free);
        float held = ReachOut.AimDegrees(
            aim.position.N(),
            (aim.position + aim.forward).N(),
            pointPack.Center().N()
        );
        bool rayHit = Physics.Raycast(
            aim.position,
            aim.forward,
            out var hit,
            PackDrop.PointSearch + 1f
        );
        bool rayOn = rayHit && hit.collider.GetComponentInParent<Backpack>() == beside;
        if (!rayOn || held > PackDrop.PointHold)
        {
            stepNote =
                setupNote
                + $"laser rule not posed (ray on the beside pack {rayOn}, hit {(rayHit ? hit.collider.name : "nothing")}, near pack {held:0} deg off)";
            yield break;
        }
        yield return Until(
            () => s.PointHand == HandIndex(free) && ReferenceEquals(s.PointPack, beside),
            1f,
            $"the pack the ray hits lost to the held pick {held:0} deg off"
        );
        if (stepOk)
            stepNote = setupNote + $"the ray-hit pack took the pick from one {held:0} deg off";
        else
            stepNote = setupNote + PointState();
    }

    /// <summary>
    /// vr.430-point-pack-open: a pack 3 m away, aimed at, is the pick and shows OutOfReach (the aim picks, never the
    /// distance); the pack the ray hits wins over a held pick inside its hold angle (<see cref="PointRayWins"/>); the near pack aimed at arms with nothing refusing (screenshot of the teal ring). The pull opens its
    /// wheel on the free hand's side, held by that trigger, with no secondary use. The holding hand moving picks
    /// nothing; the free hand moved toward a pocket picks it, and the trigger's release puts the Apple into that
    /// pocket with the holding grip still closed. Then a pull aimed away from the pack is the secondary use again.
    /// </summary>
    IEnumerator PointPackOpenStep()
    {
        yield return PointSetup();
        if (!stepOk || pointPack == null)
            yield break;
        var c = Character.localCharacter;
        bool free = pointFree;
        yield return SpawnFarPack();
        if (!stepOk)
            yield break;
        var far = spawnedPack;
        PointAt(free, far.Center());
        yield return Until(
            () => Points(free, far, DenyReason.OutOfReach),
            1f,
            "the pack aimed at 3 m away was not the pick with OutOfReach"
        );
        if (!stepOk)
        {
            stepNote = PointState();
            yield break;
        }
        yield return PointRayWins(free);
        if (!stepOk)
            yield break;
        string laser = stepNote;
        PointAt(free, pointPack.Center());
        yield return Until(
            () => Points(free, pointPack, DenyReason.None),
            1f,
            "the near pack aimed at did not arm"
        );
        if (!stepOk)
        {
            stepNote = PointState() + NearPackReach();
            yield break;
        }
        yield return ShotAt("vr-430-point-pack", pointPack.Center(), 1f);
        yield return PointOpen();
        if (!stepOk)
            yield break;
        yield return PointHolderMoves();
        if (!stepOk)
            yield break;
        var wheel = GUIManager.instance.backpackWheel;
        var start = Script(free).Position;
        for (int deg = 0; deg < 360 && !PocketChosen(wheel); deg += 30)
        {
            float a = deg * Mathf.Deg2Rad;
            SetHand(
                free,
                start + VRInput.HeadRotation * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * 0.15f
            );
            yield return PointWait(0.15f);
        }
        if (!PocketChosen(wheel))
        {
            Fail("moving the trigger hand offered no pocket to stash in");
            yield break;
        }
        byte pocket = wheel.chosenSlice.Value.slotID;
        Script(free).Trigger = 0f;
        yield return Until(
            () =>
            {
                PointWatch();
                return !c.data.usingBackpackWheel && HeldItem() == null;
            },
            2f,
            "the trigger's release did not commit and close the wheel"
        );
        if (!stepOk)
            yield break;
        yield return PointWait(0.5f);
        var slot = pointPack.GetData<BackpackData>(DataEntryKey.BackpackData).itemSlots[pocket];
        if (slot == null || slot.IsEmpty() || slot.prefab.itemID != pointApple.itemID)
        {
            Fail($"the Apple is not in pocket {pocket}, the one the trigger hand picked");
            yield break;
        }
        if (pointSawSecondary)
        {
            Fail("the held item's secondary use ran during the pull");
            yield break;
        }
        // The trigger is the secondary use again away from a pack.
        yield return GiveAndHold(pointApple);
        if (!stepOk)
            yield break;
        free = !LocalHold.ItemInLeftHand;
        PointAt(free, pointPack.Center(), 60f);
        yield return PointWait(0.3f);
        pointSawSecondary = pointSawWheel = false;
        Script(free).Trigger = 1f;
        yield return PointWait(0.4f);
        Script(free).Trigger = 0f;
        yield return Wait(0.2f);
        if (!pointSawSecondary || pointSawWheel)
            Fail($"aimed away, the pull: secondary use {pointSawSecondary}, wheel {pointSawWheel}");
        else
            stepNote =
                $"far pack OutOfReach, {laser}, near pack opened by the trigger and the Apple went into pocket {pocket}; aimed away the trigger is the secondary use";
    }

    /// <summary>
    /// vr.431-point-pack-cancel: the wheel opened as in vr.430, the holding hand moved, the trigger let go with the
    /// free hand still: the wheel closes with the cancel feel on the free hand, the Apple stays in hand and the pack
    /// stays empty.
    /// </summary>
    IEnumerator PointPackCancelStep()
    {
        yield return PointSetup();
        if (!stepOk || pointPack == null)
            yield break;
        var c = Character.localCharacter;
        bool free = pointFree;
        yield return PointOpen();
        if (!stepOk)
            yield break;
        yield return PointHolderMoves();
        if (!stepOk)
            yield break;
        float mark = CueMark();
        Script(free).Trigger = 0f;
        yield return Until(
            () => !c.data.usingBackpackWheel,
            1f,
            "the wheel stayed open after the trigger opened"
        );
        if (!stepOk)
            yield break;
        yield return ExpectFeel(free, CueFeel.Cancel, mark);
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        if (!Holding(pointApple))
            Fail("the Apple left the hand on a release over no pocket");
        else if (PackItems(pointPack, pointApple.itemID) > 0)
            Fail("the Apple went into the pack on a release over no pocket");
        else
            stepNote = "released on no pocket: cancel feel, Apple still in hand, pack empty";
    }

    /// <summary>A pull on the armed pick that must be refused with <paramref name="reason"/>: the cue, no wheel and
    /// no secondary use.</summary>
    IEnumerator PointRefused(Backpack pack, DenyReason reason)
    {
        bool free = pointFree;
        PointAt(free, pack.Center());
        yield return Until(
            () => Points(free, pack, reason),
            1f,
            $"the pack pointed at did not show {reason}"
        );
        if (!stepOk)
        {
            stepNote = PointState();
            yield break;
        }
        LookAtHand(free);
        yield return Wait(0.3f);
        pointSawSecondary = pointSawWheel = false;
        float mark = CueMark();
        Script(free).Trigger = 1f;
        // PackStash raises every pointed refusal with a plain Deny, so the budget decides: a ring, or the buzz alone.
        if (CueBudget.HapticOnly(reason))
            yield return ExpectBuzz(free, reason, mark);
        else
            yield return ExpectCue(free, reason, mark);
        yield return PointWait(0.3f);
        Script(free).Trigger = 0f;
        EndGlance();
        yield return Wait(0.2f);
        if (stepOk && (pointSawWheel || pointSawSecondary))
            Fail($"{reason}: wheel {pointSawWheel}, secondary use {pointSawSecondary}");
    }

    /// <summary>
    /// vr.432-point-pack-refusals: (a) a pack 3 m away gives OutOfReach (with the range hint), (b) a pack with every
    /// pocket filled (Backpack.Stash, Backpack.cs:119) gives PackFull, (c) an Apple packs refuse (its instance's
    /// <c>UIData.canBackpack</c> off) gives CantHolster, (d) a low wall between the aim and the pack gives NoPath, and a tall
    /// one that hides it from the eye gives nothing. Each pull gets the cue (PackFull and NoPath only their buzz), no
    /// wheel and no secondary use.
    /// </summary>
    IEnumerator PointPackRefusalsStep()
    {
        yield return PointSetup();
        if (!stepOk || pointPack == null)
            yield break;
        var c = Character.localCharacter;
        // (c) first, on the empty near pack.
        var held = HeldItem();
        held.UIData.canBackpack = false;
        try
        {
            yield return PointRefused(pointPack, DenyReason.CantHolster);
        }
        finally
        {
            if (held != null)
                held.UIData.canBackpack = true;
        }
        if (!stepOk)
            yield break;
        // (a) a pack past reach.
        yield return SpawnFarPack();
        if (!stepOk)
            yield break;
        yield return PointRefused(spawnedPack, DenyReason.OutOfReach);
        if (!stepOk)
            yield break;
        // (d) a low wall across the aim and the near pack's pivot, its top edge clear of the eye's line to the pack's top:
        // the way is shut, and the hand hears it (#144). Hidden behind a tall one, the pack says nothing. Measured on the
        // lines PackStash.Offer reads, from the pose the aim really takes: the paper height used the rig's eye, not the
        // body's head, and the step read "point hand -1, pack none", as a wall hiding the pack's top too would give.
        PointAt(pointFree, pointPack.Center());
        for (int f = 0; f < 3; f++)
            yield return null;
        var packAt = pointPack.Center();
        var from = VRRig.Instance.Aim(pointFree).position;
        var eye = c.Head;
        var across = Vector3.Lerp(packAt, from, 0.5f);
        float topLine = Mathf.Lerp(
            eye.y,
            packAt.y + PackStash.PackTopRise,
            FlatDistance(eye, across) / Mathf.Max(FlatDistance(eye, packAt), 0.01f)
        );
        if (topLine - across.y < 0.05f)
        {
            Fail(
                F(
                    $"setup: no room for a low wall: the aim's line is {across.y:0.00} and the eye's line to the pack's top {topLine:0.00} high there"
                )
            );
            yield break;
        }
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            slab.name = "PeakXR_TestRock";
            slab.layer = LayerMask.NameToLayer("Map");
            // Its top edge midway between the two lines.
            slab.transform.SetPositionAndRotation(
                new Vector3(across.x, 0.5f * (across.y + topLine) - 0.4f, across.z),
                Quaternion.LookRotation(Flat(packAt - from))
            );
            slab.transform.localScale = new Vector3(0.5f, 0.8f, 0.05f);
            Physics.SyncTransforms();
            yield return Wait(0.1f);
            yield return PointRefused(pointPack, DenyReason.NoPath);
            if (!stepOk)
                yield break;
            slab.transform.SetPositionAndRotation(
                Vector3.Lerp(eye, packAt, 0.65f),
                Quaternion.LookRotation(packAt - eye)
            );
            slab.transform.localScale = new Vector3(0.8f, 0.8f, 0.05f);
            PointAt(pointFree, packAt);
            yield return Wait(0.6f);
            if (ReferenceEquals(PackStash.Instance.PointPack, pointPack))
            {
                Fail("a pack the eye cannot see still took the pick");
                stepNote = PointState();
                yield break;
            }
        }
        finally
        {
            Destroy(slab);
        }
        if (!stepOk)
            yield break;
        // (b) fill every pocket of the near pack with Apples, then point a held one at it.
        var slots = pointPack.GetData<BackpackData>(DataEntryKey.BackpackData).itemSlots;
        for (int i = 0; i < Mathf.Min(slots.Length, pointPack.slotCount); i++)
        {
            if (HeldItem() == null)
            {
                yield return GiveAndHold(pointApple);
                if (!stepOk)
                    yield break;
            }
            if (slots[i] == null || !slots[i].IsEmpty())
                continue;
            pointPack.Stash(c, (byte)i);
            yield return Until(
                () => HeldItem() == null,
                2f,
                $"Backpack.Stash did not take pocket {i}"
            );
            if (!stepOk)
                yield break;
        }
        if (HeldItem() == null)
            yield return GiveAndHold(pointApple);
        if (!stepOk)
            yield break;
        pointFree = !LocalHold.ItemInLeftHand;
        yield return GripTo(!pointFree, 1f, 0.1f);
        yield return PointRefused(pointPack, DenyReason.PackFull);
        if (stepOk)
            stepNote =
                "CantHolster, OutOfReach, NoPath and PackFull each refused the pull with their cue: "
                + cueNote;
    }

    /// <summary>
    /// vr.433-point-pack-secondary-kept: aimed 40 degrees off the pack, a pull is the secondary use; swung onto the
    /// pack mid-pull it stays so, with no wheel. Armed on the pack and then aimed away until the ring goes off (inside
    /// the lost pick's grace), a pull is still the secondary use. With empty hands the free trigger reaches and no pick arms.
    /// </summary>
    IEnumerator PointPackSecondaryKeptStep()
    {
        yield return PointSetup();
        if (!stepOk || pointPack == null)
            yield break;
        var c = Character.localCharacter;
        bool free = pointFree;
        var stash = PackStash.Instance;
        PointAt(free, pointPack.Center(), 40f);
        yield return PointWait(0.3f);
        pointSawSecondary = pointSawWheel = false;
        Script(free).Trigger = 1f;
        yield return PointWait(0.3f);
        bool offSecondary = pointSawSecondary;
        PointAt(free, pointPack.Center());
        pointSawSecondary = false;
        yield return PointWait(0.4f);
        bool swungSecondary = c.input.useSecondaryIsPressed;
        Script(free).Trigger = 0f;
        yield return PointWait(0.2f);
        if (!offSecondary || !swungSecondary || pointSawWheel)
        {
            Fail(
                $"a pull started off the pack: secondary {offSecondary}, still secondary on the pack {swungSecondary}, wheel {pointSawWheel}"
            );
            yield break;
        }
        yield return Until(
            () => Points(free, pointPack, DenyReason.None),
            1f,
            "the pack did not arm"
        );
        if (!stepOk)
            yield break;
        PointAt(free, pointPack.Center(), 40f);
        // Pull on the first frame the ring is off, one frame into the grace. The new aim reaches TickPoint 2-3 frames
        // after the script sets it (EarlyUpdate sample, RigDriver.UpdateHands in LateUpdate): run 13's fixed 0.1 s
        // at 34 ms frames pulled while the pick was still armed, which the product rightly claims (#101).
        float aimedAt = Now;
        int aimedFrame = Time.frameCount;
        while (stash.PointHand == HandIndex(free) && Now - aimedAt < 0.5f)
            yield return null;
        if (stash.PointHand == HandIndex(free))
        {
            Fail(
                "the pick stayed armed 0.5 s after the hand aimed 40 deg off the pack: "
                    + PointState()
            );
            yield break;
        }
        var offAim = VRRig.Instance.Aim(free);
        string atPull =
            $"ring off after {Time.frameCount - aimedFrame} frames ({Now - aimedAt:0.00} s), aim {ReachOut.AimDegrees(offAim.position.N(), (offAim.position + offAim.forward).N(), pointPack.Center().N()):0} deg off the pack";
        pointSawSecondary = pointSawWheel = false;
        Script(free).Trigger = 1f;
        yield return PointWait(0.4f);
        Script(free).Trigger = 0f;
        yield return PointWait(0.2f);
        if (!pointSawSecondary || pointSawWheel)
        {
            Fail(
                $"a pull in the lost pick's grace: secondary {pointSawSecondary}, wheel {pointSawWheel}; {atPull}"
            );
            yield break;
        }
        // Empty hands: the trigger is the game's reach, and no pack pick arms.
        yield return DropHeld();
        if (!stepOk)
            yield break;
        yield return GripTo(!free, 0f, 0.1f);
        bool reach = PhysicalInteraction.UseHandLeft(c, secondary: true);
        PointAt(reach, pointPack.Center());
        yield return PointWait(0.3f);
        bool armed = stash.PointHand >= 0;
        pointSawSecondary = pointSawWheel = false;
        Script(reach).Trigger = 1f;
        yield return PointWait(0.4f);
        Script(reach).Trigger = 0f;
        yield return Wait(0.2f);
        if (armed || !pointSawSecondary || pointSawWheel)
            Fail(
                $"empty hands: a pick armed {armed}, the reach pressed {pointSawSecondary}, wheel {pointSawWheel}"
            );
        else
            stepNote =
                "a pull not started on an armed pick stayed the secondary use (off the pack, swung on, in the grace: "
                + atPull
                + "); empty hands reach";
    }
}
