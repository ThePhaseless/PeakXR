using System.Collections;
using Peak;
using PeakXR.Avatar;
using PeakXR.Framework;
using PeakXR.Interact.Lights;
using PeakXR.Interact.Physical;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>Glide, worn-pack and rocket rows of <see cref="ItemHandUses"/> (#214): items that act while held in the
/// air or worn on the back. Every row moves the body, so each sets <see cref="warpedForProp"/> for the row teardown's
/// <see cref="WarpBack"/>.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Metres the glider row warps the body up: long enough for a second of glide before the ground.</summary>
    const float WornGlideHeight = 14f;

    /// <summary>A glide's mean descent may be at most this share of a free fall's over the same airborne time.</summary>
    const float WornGlideDescent = 0.6f;

    /// <summary>Seconds from <c>Rocketpack.lit</c> to its push: 2.9 s, then 0.1 s more (Rocketpack.cs:44-48).</summary>
    const float WornRocketFuse = 3f;

    /// <summary>Metres the jetpack must lift the body past a plain jump: small enough for the weaker push at a low frame
    /// rate, more than two jumps differ.</summary>
    const float WornJetLift = 0.5f;

    /// <summary>Least rise (m) of the plain jump that sets the jetpack's bar; under it the jump did not happen.</summary>
    const float WornPlainJumpMin = 0.3f;

    /// <summary>Farthest the torch hand may sit from its shoulder at the worn fuse (m): a stretched arm.</summary>
    const float WornArm = 0.75f;

    /// <summary>Seconds the worn fuse's light holds (RocketFuse.GetInteractTime, RocketFuse.cs:50-53).</summary>
    const float RocketFuseHold = 1f;

    /// <summary>Passes that turn the wrist so the torch points from the hand at the worn fuse.</summary>
    const int WornAimPasses = 3;

    /// <summary>Seconds for the hand to catch the controller and the weld to take the torch back (about 1 s in the
    /// 11-25..28 runs) before the flame is aimed at the worn fuse.</summary>
    const float WornWeldWait = 3f;

    /// <summary>Seconds each wrist aim is held before the next: the hand turns on its spring.</summary>
    const float WornTipSettle = 0.3f;

    /// <summary>Metres off the worn fuse's bounds within which the steer leaves the flame be: well inside the light's
    /// touch (<see cref="FireGestures.OwnFuseTouch"/>, 0.12 and up), so a sway does not carry it out.</summary>
    const float WornFlameBand = 0.02f;

    /// <summary>
    /// Glider held while airborne. The game glides only a held glider off the ground with stamina left
    /// (Glider.FixedUpdate, Glider.cs:50-98: <c>_gliding</c> is cleared at :52 and set at :78) and slows the fall
    /// through <c>CharacterMovement.ApplyGlider</c>. The body warps 14 m up (as vr.145 does) and the glide is judged
    /// against a free fall over the same airborne time.
    /// </summary>
    IEnumerator WornGlide(Item item)
    {
        var c = Character.localCharacter;
        if (
            Physics.Raycast(
                c.Center,
                Vector3.up,
                WornGlideHeight + 1f,
                HelperFunctions.terrainMapMask
            )
        )
        {
            SetupSkip("no open sky above the player for the glide");
            yield break;
        }
        yield return GiveAndHold(item);
        if (!stepOk)
            yield break;
        var held = HeldItem();
        bool holdLeft = LocalHold.ItemInLeftHand;
        yield return GripTo(holdLeft, 1f, 0.1f);
        var info = new ItemHoldInfo();
        info.Bind(held);
        string hands = "one hand";
        if (info.Profile.Handedness != Core.Handedness.OneHand)
        {
            // The second hand on the wing, as vr.14 joins it.
            bool free = !holdLeft;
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
            yield return WaitFor(() => LocalHold.TwoHand, 2f);
            hands = LocalHold.TwoHand ? "both hands" : "both hands asked, the second did not join";
        }
        var gliding = GameMember.Field<Glider, bool>("_gliding");
        warpedForProp = true;
        SandboxActions.Warp(c, c.Center + Vector3.up * WornGlideHeight);
        yield return WaitFor(() => !c.warping && !c.data.isGrounded, 2f);
        if (c.data.isGrounded)
        {
            Fail("could not set up: the warp up did not leave the ground");
            yield break;
        }
        // A held copy can be swapped across a warp (FlameToFuse's torch was): read it again.
        held = HeldItem();
        var glider = held != null ? held.GetComponentInChildren<Glider>(true) : null;
        // The copy can be gone by the landing wait below.
        string heldName = held != null ? held.name : "";
        if (glider == null)
        {
            Fail("could not set up: no glider in hand after the warp up");
            yield break;
        }
        float g = -Physics.gravity.y;
        float t0 = Now,
            lastT = t0,
            glideTime = 0f,
            drop = 0f,
            across = 0f,
            freeFall = 0f;
        var lastAt = c.Center;
        while (Now - t0 < 3f && !c.data.isGrounded)
        {
            yield return null;
            float now = Now,
                dt = now - lastT;
            var at = c.Center;
            if (glider != null && gliding(glider))
            {
                glideTime += dt;
                drop += lastAt.y - at.y;
                across += FlatDistance(lastAt, at);
                // A free fall from rest at t0 covers g * tau * dt in this frame.
                freeFall += g * ((lastT + now) * 0.5f - t0) * dt;
            }
            lastAt = at;
            lastT = now;
        }
        float airborne = Now - t0;
        float stamina = c.data.currentStamina,
            fallSeconds = c.data.fallSeconds;
        yield return WaitFor(() => c.data.isGrounded, 6f);
        float span = Mathf.Max(glideTime, 1e-3f);
        var note = F(
            $"{heldName} in {hands}: glided {glideTime:0.00} s of {airborne:0.00} s airborne, descent {drop / span:0.0} m/s against a free fall's {freeFall / span:0.0} m/s, across {across / span:0.0} m/s; stamina {stamina:0.00}, fallSeconds {fallSeconds:0.00}"
        );
        if (glideTime < 1f)
            Fail("the glider did not glide for 1 s: " + note);
        else if (drop > WornGlideDescent * freeFall)
            Fail("the glide fell nearly as fast as a free fall: " + note);
        else if (across / span <= 1f)
            Fail("the glide did not carry the body forward: " + note);
        else
            stepNote = note;
    }

    /// <summary>
    /// Fannypack or Jetpack worn by hand: the ground pack gripped comes into that hand (the pack carry, #257) and
    /// opening the grip behind the shoulder puts it on (<see cref="WornWear"/>).
    /// A jetpack then climbs on the held jump button (CharacterMovement.cs:205-212, TryJetpack :426-466, the push in
    /// JetpackRPC :585-616) and burns fuel. God mode stays on, so the drop after costs nothing.
    /// </summary>
    IEnumerator WornPack(Item item)
    {
        var c = Character.localCharacter;
        bool left = !VRInput.LeftHanded;
        yield return WornWear(item, left);
        if (!stepOk)
            yield break;
        var slot = c.player.backpackSlot;
        var type = item is Backpack bp ? bp.backpackType : slot.backpackType;
        if (slot.backpackType != type)
        {
            Fail($"the worn slot holds a {slot.backpackType}, not the {type}");
            yield break;
        }
        if (type != BackpackSlot.BackpackType.Jetpack)
        {
            stepNote = $"{item.name} worn ({wornPick})";
            yield break;
        }
        if (!slot.data.TryGetDataEntry<FloatItemData>(DataEntryKey.Fuel, out var fuel))
        {
            Fail("the worn jetpack has no Fuel entry (JetpackItem.cs:15-19 registers it)");
            yield break;
        }
        float fuelBefore = fuel.Value;
        // The strap solve runs only for a pack in a hand (Held, or a Worn carry's stand-in): with the jetpack worn and
        // no carry, and in flight, it must cost nothing (a low frame rate here once looked like it).
        var solver = Avatar.AvatarPoseDriver.Of(c);
        int solvesBefore = solver != null ? solver.StrapSolves : 0;
        // The jetpack moves the body; the teardown's WarpBack brings it home.
        warpedForProp = true;
        // A plain jump first, the button tapped (TryJetpack waits 0.3 s, CharacterMovement.cs:444): the bar the
        // jetpack has to clear. The game pushes once per rendered frame (JetpackRPC from Update, :207-209, :615), so
        // its climb shrinks with the frame rate: 1.78 m at 24 fps against 3.58 m at 40 fps for the same fuel.
        float plainY0 = c.Center.y;
        float plainTop = plainY0;
        yield return PressJump();
        for (float until = Now + 1.5f; Now < until; )
        {
            plainTop = Mathf.Max(plainTop, c.Center.y);
            yield return null;
        }
        yield return WaitFor(() => c.data.isGrounded, 3f);
        yield return Wait(0.3f);
        float plain = plainTop - plainY0;
        // A plain jump that never left the ground sets no bar: the jetpack would only have to clear 0.5 m.
        if (plain < WornPlainJumpMin)
        {
            SetupFailed(
                F(
                    $"the plain jump before the jetpack rose only {plain:0.00} m (under {WornPlainJumpMin:0.0} m): no bar for the jetpack to clear"
                )
            );
            yield break;
        }
        float y0 = c.Center.y;
        float top = y0;
        int frames = 0;
        float heldFor = 0f;
        yield return PressJump();
        // TryJetpack waits 0.3 s after the jump (CharacterMovement.cs:444).
        for (float until = Now + 0.35f; Now < until; )
        {
            top = Mathf.Max(top, c.Center.y);
            yield return null;
        }
        Script(DomLeft).Primary = true;
        for (float start = Now, until = Now + 1.5f; Now < until; )
        {
            top = Mathf.Max(top, c.Center.y);
            frames++;
            heldFor = Now - start;
            yield return null;
        }
        Script(DomLeft).Primary = false;
        float fuelAfter = slot.data.TryGetDataEntry<FloatItemData>(DataEntryKey.Fuel, out var f)
            ? f.Value
            : fuelBefore;
        yield return WaitFor(() => c.data.isGrounded, 5f);
        float need = plain + WornJetLift;
        int strapSolves = (solver != null ? solver.StrapSolves : 0) - solvesBefore;
        var note = F(
            $"{item.name} worn ({wornPick}); rose {top - y0:0.00} m on the jump button held, a plain jump {plain:0.00} m (needs {need:0.00} m), {frames / Mathf.Max(heldFor, 1e-3f):0} fps while held, fuel {fuelBefore:0.0} to {fuelAfter:0.0}, {strapSolves} strap solves over both jumps"
        );
        if (strapSolves != 0)
            Fail("the strap solve ran with the jetpack worn and no carry: " + note);
        else if (top - y0 < need)
            Fail(F($"the jetpack did not climb {WornJetLift:0.0} m past a plain jump: ") + note);
        else if (fuelAfter >= fuelBefore)
            Fail("the jetpack burned no fuel: " + note);
        else
            stepNote = note;
    }

    /// <summary>
    /// Rocketpack. Clause A: a lit torch's flame on a ground pack's fuse (RocketFuse.Interact_CastFinished,
    /// RocketFuse.cs:101-111) lights it; 3 s later it pushes itself along its own up for 3 s, then blows up and is
    /// destroyed (Rocketpack.RPCA_Light, Rocketpack.cs:36-66). The direction is not judged: the pack lies however it
    /// landed. Clause B: a second pack worn through the Wear slice, and the torch brought to the wearer's own fuse
    /// (<c>CharacterBackpackHandler.rocketPackFuse</c>, CharacterBackpackHandler.cs:23, shown at :74) lights it
    /// (RPCA_Light :209) and fires it (RPCA_Fire :228), which lifts the body. A held pack lit by its own use
    /// (Peak/Action_LightRocketPack.cs:7) is not covered.
    /// </summary>
    IEnumerator WornRocket(Item item)
    {
        var c = Character.localCharacter;
        var torchPrefab = FindItem(SandboxActions.Items, "Torch");
        if (torchPrefab == null)
        {
            SetupSkip("no Torch item to light the fuse with");
            yield break;
        }
        // The light gesture's gate flips in the run log, so a red names a moved flame or a dropped hold (#235).
        FireGestures.TraceLightFor(60f);
        OnRestore(() => FireGestures.TraceLightFor(0f));
        string held =
            item.GetComponentInChildren<Action_LightRocketPack>(true) != null
                ? "; held-pack light (Action_LightRocketPack) not covered"
                : "";

        // Clause A: the ground pack.
        if (!SandboxActions.SpawnItemAt(item, GroundAhead(1.2f)))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        var go = SandboxActions.LastSpawned;
        spawned.Add(go);
        yield return Wait(0.6f);
        var rocket = go != null ? go.GetComponentInChildren<Rocketpack>(true) : null;
        var fuse = go != null ? go.GetComponentInChildren<RocketFuse>(true) : null;
        if (rocket == null || fuse == null)
        {
            Fail(
                "the spawned Rocketpack has no Rocketpack or RocketFuse: " + UseRowComponents(item)
            );
            yield break;
        }
        yield return FlameToFuse(torchPrefab, fuse, () => rocket != null && rocket.lit, 6f);
        if (!stepOk)
            yield break;
        if (rocket == null || !rocket.lit)
        {
            Fail("the flame did not light the ground pack's fuse: " + flameNote);
            yield break;
        }
        float fireAt = Now + WornRocketFuse;
        var lay = rocket.transform.position;
        // Pull the torch back, as a player steps back from a lit fuse.
        yield return StandUp(torchLeft);
        float travel = 0f,
            goneAt = -1f;
        while (Now < fireAt + 8f)
        {
            if (rocket == null)
            {
                goneAt = Now;
                break;
            }
            if (Now <= fireAt + 4f)
                travel = Mathf.Max(travel, Vector3.Distance(rocket.transform.position, lay));
            yield return null;
        }
        var noteA = F(
            $"ground pack lit, travelled {travel:0.00} m in 4 s of firing, destroyed {(goneAt < 0f ? "never" : (goneAt - fireAt).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s after firing")}"
        );
        if (travel < 3f)
        {
            Fail("the lit ground pack did not fly 3 m: " + noteA + held);
            yield break;
        }
        if (goneAt < 0f)
        {
            Fail("the lit ground pack was not destroyed within 8 s of firing: " + noteA + held);
            yield break;
        }

        // Clause B: the worn pack, lit by the torch still in hand.
        var torch = HeldItem();
        if (torch == null || !HandLights.IsLit(torch))
        {
            Fail("could not set up: no lit torch in hand after the ground pack; " + noteA);
            yield break;
        }
        bool tl = LocalHold.ItemInLeftHand;
        torchLeft = tl;
        // The flame up and out to its side, off the second pack's fuse while the other hand wears it.
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(
            tl,
            head + right * (tl ? -0.35f : 0.35f) + forward * 0.1f - Vector3.up * 0.2f,
            0.4f
        );
        yield return WornWear(item, !tl);
        if (!stepOk)
            yield break;
        if (c.player.backpackSlot.backpackType != BackpackSlot.BackpackType.Rocketpack)
        {
            Fail($"the worn slot holds a {c.player.backpackSlot.backpackType}, not a Rocketpack");
            yield break;
        }
        yield return WornOwnFuse(tl);
        if (!stepOk)
            yield break;
        stepNote = noteA + "; " + stepNote + held;
    }

    /// <summary>How the pack was put on, for the note.</summary>
    string wornPick = "";

    /// <summary>
    /// Wears <paramref name="prefab"/> the player's way: spawned on the ground ahead and gripped with the
    /// <paramref name="left"/> hand, which picks it up into that hand (the game's pickup into the back slot, then held
    /// as a pack carry, Inventory.PackHold); the hand goes behind the shoulder and opens, which puts it on (hotbar 4,
    /// <c>EquipSlot(None)</c>). With <c>Inventory.PackPanel</c> off the script wears it (<c>Backpack.Wear</c>,
    /// Backpack.cs:51-54), as the wheel's Wear slice would. Sets <see cref="useRowWore"/> once it is on the back.
    /// </summary>
    IEnumerator WornWear(Item prefab, bool left)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        // vr.29 run 29: a pack dropped into the plane's hull landed out of reach; face open ground first.
        if (ClearHeading(c, rig, out float turn, out _))
        {
            rig.RotateYaw(turn);
            yield return Wait(0.5f);
        }
        if (!SandboxActions.SpawnItemAt(prefab, GroundAhead(0.6f)))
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
        // A Rocketpack rolls on a slope: it ended 0.94 m out on a full run and 2-3 m out on filtered ones, with the
        // hand chasing it past a player's reach, and frozen once it had rolled, the step beside it left the grip with
        // no candidate (run b5). Held still where it spawns, as SpawnTestItem's are (#235).
        if (pack.rig != null)
            pack.rig.isKinematic = true;
        yield return Wait(0.6f);
        if (pack == null)
        {
            Fail("could not set up: the spawned pack is gone");
            yield break;
        }
        if (!InStoopReach(c, pack.Center()))
        {
            Fail(
                F(
                    $"could not set up: the spawned pack lies past a stooped reach, {FlatDistance(c.Center, pack.Center()):0.00} m from the body"
                )
            );
            yield break;
        }
        if (!Inventory.PackHold.PanelOn)
        {
            pack.Wear(c);
            wornPick = "worn by the script, Inventory.PackPanel off";
            yield return Until(() => !c.player.backpackSlot.IsEmpty(), 3f, "the pack was not worn");
            useRowWore = !c.player.backpackSlot.IsEmpty();
            yield return Wait(0.5f);
            yield break;
        }
        var at = pack.Center();
        yield return ReachDown(left, () => pack != null ? at = pack.Center() : at, 0.6f);
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return Until(
            () => !c.player.backpackSlot.IsEmpty(),
            3f,
            "the grip did not pick the pack up"
        );
        if (!stepOk)
            yield break;
        yield return StandUp(left);
        var inv = Inventory.BodyInventory.Instance;
        int shoulder = -1;
        for (int i = 0; i < inv.Count; i++)
        {
            if (inv.Slot(i).GameSlot == 3)
                shoulder = i;
        }
        if (shoulder < 0)
        {
            Fail("no body slot for the backpack");
            yield break;
        }
        // Behind the shoulder with the grip still closed, then open: the carry puts the pack on.
        yield return MoveTo(left, () => rig.Origin.TransformPoint(inv.Anchor(shoulder)), 0.6f);
        wornPick = "picked up into the hand and put on behind the shoulder";
        yield return GripTo(left, 0f, 0.1f);
        yield return Until(
            () => !c.player.backpackSlot.IsEmpty() && !PackInHand(c),
            3f,
            "the pack was not put on behind the shoulder"
        );
        useRowWore = !c.player.backpackSlot.IsEmpty();
        if (!stepOk)
        {
            stepNote = F(
                $"slot 3 selected {PackInHand(c)}, carry {Inventory.PackHold.Instance.CarryHand}, last act {Inventory.PackHold.Instance.LastAct}, refusal {Inventory.PackHold.Instance.LastRefusal}"
            );
            yield break;
        }
        yield return Wait(0.5f);
    }

    /// <summary>The pack is the held item (slot 3 selected), not on the back.</summary>
    static bool PackInHand(Character c)
    {
        var s = c.refs.items.currentSelectedSlot;
        return s.IsSome && s.Value == 3;
    }

    /// <summary>The worn fuse's collider as FireGestures' touch search sees it: an overlap on
    /// <c>HelperFunctions.AllPhysical</c> (HelperFunctions.cs:21) that takes triggers.</summary>
    static string FuseColliderNote(Collider col) =>
        col == null
            ? "none"
            : $"{col.GetType().Name} on layer {LayerMask.LayerToName(col.gameObject.layer)} (in AllPhysical {(HelperFunctions.AllPhysical.value & (1 << col.gameObject.layer)) != 0}), trigger {col.isTrigger}, enabled {col.enabled && col.gameObject.activeInHierarchy}";

    /// <summary>The <paramref name="left"/> arm's shoulder joint (its upper arm part), as Lean's Shoulders reads it.</summary>
    static Vector3 WornShoulder(Character c, bool left) =>
        c.refs.ragdoll.partDict.TryGetValue(
            left ? BodypartType.Arm_L : BodypartType.Arm_R,
            out var arm
        )
            ? arm.Rig.position
            : c.Center;

    /// <summary>
    /// The held lit torch brought down past the <paramref name="left"/> hip and behind it onto the wearer's own rocket
    /// fuse, the hand kept within a player's reach of the eye all the way (<see cref="TowardInReach"/>) and within
    /// <see cref="WornArm"/> of the drawn shoulder; then the fuse lights (<c>rocketLit</c>), fires
    /// (<c>rocketActive</c>, CharacterBackpackHandler.cs:209-250) and must lift the body 3 m within 4 s of firing.
    /// After a light it always waits out the flight and the landing, so the teardown never warps a flying body.
    /// </summary>
    IEnumerator WornOwnFuse(bool left)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var mv = c.refs.movement;
        var fuseGo = c.refs.backpackHandler.rocketPackFuse;
        yield return WaitFor(() => fuseGo != null && fuseGo.activeInHierarchy, 1f);
        var fuse = fuseGo != null ? fuseGo.GetComponentInChildren<RocketFuse>(true) : null;
        if (fuse == null || !fuseGo.activeInHierarchy)
        {
            Fail("the worn Rocketpack shows no fuse on the back");
            yield break;
        }
        // The ground pack's light spent part of the trace's line budget on the same torch.
        FireGestures.TraceLightFor(40f);
        var fuseCol = fuse.GetComponentInChildren<Collider>();
        Vector3 Touch() => fuseCol != null ? fuseCol.bounds.center : fuse.transform.position;
        var torch = HeldItem();
        var flame = torch != null ? FireGestures.FlamePoint(torch) : null;
        if (flame == null && torch != null)
            flame = torch.transform;
        if (flame == null)
        {
            Fail("could not set up: the torch left the hand on the wear");
            yield break;
        }
        // Reach in tracking space, the player's metres: the flame leads the hand by up to the torch's length.
        Vector3 Track(Vector3 world) => rig.Origin.InverseTransformPoint(world);
        float lead = Mathf.Min(
            Vector3.Distance(Track(rig.Hand(left).position), Track(flame.position)),
            TorchInHand
        );
        float centre = Vector3.Distance(Track(WornShoulder(c, left)), Track(Touch()));
        // From the player's eye to where the light takes the flame: the fuse's bounds less the gesture's touch. Measured
        // to the collider's middle from the drawn shoulder, which hangs 0.36 m behind the player's eye, it read 1.17 m
        // of 1.17 at world scale 1.10 whatever the flame could do (#352).
        var eye = ScriptedEye();
        var nearest =
            fuseCol != null
                ? Track(fuseCol.ClosestPointOnBounds(rig.Origin.TransformPoint(eye)))
                : Track(Touch());
        float need = Vector3.Distance(eye, nearest) - FireGestures.OwnFuseTouch / rig.Scale;
        if (need > MaxHandFromEye + lead)
        {
            Fail(
                F(
                    $"worn rocket fuse out of a player's reach: its light starts {need:0.00} m from the eye (a hand reaches {MaxHandFromEye:0.00} m, the flame {lead:0.00} m past it) at world scale {1f / rig.Scale:0.00}"
                )
            );
            yield break;
        }
        void HoldToShoulder()
        {
            var shoulder = Track(WornShoulder(c, left));
            ref var hand = ref Script(left);
            hand.Position = shoulder + Vector3.ClampMagnitude(hand.Position - shoulder, WornArm);
        }
        bool Lit() => mv.rocketLit || mv.rocketActive;
        float closest = float.MaxValue;
        float Off() =>
            fuseCol != null
                ? Vector3.Distance(fuseCol.ClosestPointOnBounds(flame.position), flame.position)
                : Vector3.Distance(Touch(), flame.position);
        // FlameToFuse's held tip pointed the flame forward and down at a ground fuse; drop it before the reach back.
        FreeTurn(left);
        var driver = AvatarPoseDriver.Of(c);
        bool Welded() => driver == null || !driver.HeldReleased;
        // What the reach and the game made of the touch, every frame from here to the light, to tell a missed reach
        // from a refused light: the flame's nearest (on the hand and at all), the time the torch rode free of the hand,
        // the fuse hovered (the flame's interact target, FireGestures), held, and how far its 1 s hold ran. A light can
        // come during the reach (run b2), so the watch starts before it.
        float hovered = 0f,
            heldFor = 0f,
            progress = 0f,
            inTouch = 0f,
            freeFor = 0f,
            welded = float.MaxValue;
        bool watching = true,
            litFree = false;
        IEnumerator Watch()
        {
            while (watching && flame != null)
            {
                float off = Off();
                closest = Mathf.Min(closest, off);
                if (Welded())
                    welded = Mathf.Min(welded, off);
                else
                    freeFor += Time.deltaTime;
                var interaction = Interaction.instance;
                if (off <= FireGestures.OwnFuseTouch)
                    inTouch += Time.deltaTime;
                if (interaction != null && ReferenceEquals(interaction.currentHovered, fuse))
                    hovered += Time.deltaTime;
                if (
                    interaction != null
                    && ReferenceEquals(interaction.currentHeldInteractible, fuse)
                )
                {
                    heldFor += Time.deltaTime;
                    progress = Mathf.Max(progress, interaction.constantInteractableProgress);
                }
                if (Lit())
                {
                    litFree = !Welded();
                    yield break;
                }
                yield return null;
            }
        }
        StartCoroutine(Watch());
        // The fuse sits low on the back, 0.73 m under the torch's shoulder (run b1): a player reaches it as a back
        // pocket, the hand down past the hip and behind it, the torch tipped in toward the fuse. Over the shoulder the
        // flame hung at 0.12-0.15 m with the arm at its stretch, and the hand trailed the controller so far that the
        // weld let the torch go (#235). Beside the hip first, so the torch does not sweep through the body.
        HeadFrame(out _, out var level, out var across);
        var side = left ? -across : across;
        var torchShoulder = Track(WornShoulder(c, left));
        // Every goal in a player's reach: the hand went 1.26-1.36 m from the eye here, lit the fuse from a pose nobody can
        // hold, and at world scale 1.10 the cap below took it back, and the flame off the fuse, 0.1 s short of the light
        // (#352).
        yield return MoveTrack(
            left,
            TowardInReach(torchShoulder + side * 0.2f + Vector3.down * 0.45f),
            0.6f
        );
        var pocket = torchShoulder + side * 0.1f + Vector3.down * 0.55f - level * 0.1f;
        var fuseAt = Track(Touch());
        var grip = fuseAt + (pocket - fuseAt).normalized * lead;
        yield return MoveTrack(
            left,
            TowardInReach(torchShoulder + Vector3.ClampMagnitude(grip - torchShoulder, WornArm)),
            0.6f
        );
        // Past the weld's release the torch rides the controller's pose free of the hand (AvatarPoseDriver.Held): that
        // flame reached the fuse, then lost it when the hand caught up and the weld took the torch back, at 0.96-0.99
        // of the light's hold or before it (#235). Every flame judged from here rides the hand.
        yield return WaitFor(() => Welded() || Lit(), WornWeldWait);
        if (!Welded() && !Lit())
        {
            watching = false;
            Fail(
                F(
                    $"could not set up: the torch stayed free of the hand {WornWeldWait:0} s after the reach behind the hip, hand {Vector3.Distance(Track(WornShoulder(c, left)), Script(left).Position):0.00} m from the shoulder"
                )
            );
            yield break;
        }
        // The wrist turns the torch from the hand onto the fuse, a few passes as the hand turns on its spring. A turn
        // that lets the torch go is no pose the hand holds it in. The waits for it to come back share one
        // WornWeldWait, so the row stays inside its budget (UseRowBudget).
        int aimsFree = 0;
        float aimWeldLeft = WornWeldWait;
        string unwelded = "";
        for (int pass = 0; pass < WornAimPasses && flame != null && !Lit(); pass++)
        {
            var hand = Track(rig.Hand(left).position);
            HoldTurn(
                left,
                Quaternion.FromToRotation(Track(flame.position) - hand, Track(Touch()) - hand)
                    * Script(left).Rotation
            );
            yield return Wait(WornTipSettle);
            if (!Welded())
            {
                aimsFree++;
                float waitFrom = Now;
                yield return WaitFor(Welded, aimWeldLeft);
                aimWeldLeft = Mathf.Max(0f, aimWeldLeft - (Now - waitFrom));
                if (!Welded())
                    unwelded = F(
                        $"; the torch stayed free of the hand after aim {pass + 1}, the weld's {WornWeldWait:0} s spent"
                    );
            }
        }
        for (float end = Now + 6f; Now < end && flame != null && !Lit(); )
        {
            float off = Off();
            // Closed on the measured flame through the light's 1 s hold too (RocketFuse.GetInteractTime,
            // RocketFuse.cs:50-53): the body sways and the hand rides its spring, so a controller left still once the
            // game held the fuse let the flame drift out within about 10 frames (#235). With the torch let go the
            // controller waits for the hand, so it never runs ahead of the arm.
            if (Welded() && off > WornFlameBand)
                SteerBack(left, flame.position, Touch());
            HoldToShoulder();
            CapHandToReach(left);
            yield return null;
        }
        watching = false;
        // A frame for the watch to see a light that came on the loop's last frame.
        yield return null;
        static string Metres(float m) =>
            m < float.MaxValue
                ? m.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m"
                : "never";
        var reach = F(
            $"{(Lit() ? (litFree ? "lit with the torch free of the hand; " : "lit with the torch on the hand; ") : "")}flame closest {Metres(closest)} to the worn fuse ({inTouch:0.0} s within its {FireGestures.OwnFuseTouch:0.00} m touch at world scale {1f / rig.Scale:0.00}), on the hand {Metres(welded)}, the torch free of the hand {freeFor:0.0} s of the reach and hold and on {aimsFree} of {WornAimPasses} aims{unwelded}; fuse {centre:0.00} m from the shoulder ({Track(Touch()).y - Track(WornShoulder(c, left)).y:+0.00;-0.00} m up from it, {Vector3.Distance(Track(WornShoulder(c, !left)), Track(Touch())):0.00} m from the other), hand {Vector3.Distance(Track(WornShoulder(c, left)), Script(left).Position):0.00} m from it and {Vector3.Distance(ScriptedEye(), Script(left).Position):0.00} m from the eye, the light's start {need:0.00} m from the eye; the game hovered the fuse {hovered:0.0} s, held it {heldFor:0.0} s, hold progress {progress:0.00}, fuse takes a light {fuse.IsInteractible(c)}; fuse collider {FuseColliderNote(fuseCol)}"
        );
        if (!Lit())
        {
            // A flame in the light's touch (FireGestures.OwnFuseTouch) for its 1 s hold, on the hand or free of it, that did
            // not light the fuse is the game refusing it: a real fail. Short of that the reach did not set the light up.
            Fail(
                (
                    inTouch >= RocketFuseHold
                        ? "the flame on the worn fuse did not light it: "
                        : F(
                            $"could not set up: the flame stayed on the worn fuse {inTouch:0.0} s of the light's {RocketFuseHold:0} s hold: "
                        )
                ) + reach
            );
            yield break;
        }
        // Lit: the pack fires whatever the judge says, so the flight is waited out on every path from here.
        warpedForProp = true;
        yield return StandUp(left);
        yield return WaitFor(() => mv.rocketActive, WornRocketFuse + 1f);
        bool fired = mv.rocketActive;
        float y0 = c.Center.y,
            top = y0;
        for (float until = Now + 4f; fired && Now < until; )
        {
            top = Mathf.Max(top, c.Center.y);
            yield return null;
        }
        yield return WaitFor(() => !mv.rocketActive, 3f);
        yield return WaitFor(() => c.data.isGrounded, 6f);
        var note = F(
            $"worn pack lit and {(fired ? "fired" : "never fired")}, body rose {top - y0:0.00} m in 4 s; {reach}"
        );
        if (!fired)
            Fail("the lit worn pack did not fire: " + note);
        else if (top - y0 < 3f)
            Fail("the worn rocket did not lift the body 3 m: " + note);
        else
            stepNote = note;
    }
}
