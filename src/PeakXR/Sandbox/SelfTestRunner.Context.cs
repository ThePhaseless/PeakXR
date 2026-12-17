using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Comfort;
using PeakXR.UI.Common;
using PeakXR.UI.Spatial;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using Zorro.Core;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// The <c>mob.*</c> entities that break when spawned alone (<see cref="SpawnStyle.Unsupported"/>), each made through
/// the context the game itself creates them in: the item or call that spawns them, the death that leaves them
/// behind, the segment that holds their spawner. Every step removes what it made and puts the player back.
/// Tornado runs after the segment jump that reaches a <c>TornadoSpawner</c>; the three death steps run last.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Resolved by <see cref="SelfTestFeature"/>: <c>BingBongForceAbilities.bingbong</c> (BingBongForceAbilities.cs:10).</summary>
    internal static AccessTools.FieldRef<BingBongForceAbilities, Transform> BingBongRef;

    /// <summary>Resolved by <see cref="SelfTestFeature"/>: <c>Tornado.caughtCharacters</c> (Tornado.cs:44).</summary>
    internal static AccessTools.FieldRef<Tornado, List<Character>> TornadoCaughtRef;

    /// <summary>Resolved by <see cref="SelfTestFeature"/>: private <c>TornadoSpawner.SpawnTornado</c> (TornadoSpawner.cs:43).</summary>
    internal static MethodInfo SpawnTornadoMethod;

    /// <summary>Death steps in run order. Each kills the solo player, so they run after everything else.</summary>
    static readonly string[] DeathMobs =
    {
        "MushroomZombie_Player",
        "PetrifiedScout",
        "PlayerGhost",
    };

    bool tornadoPending;
    bool tornadoSpawnerOff;
    readonly List<string> deathPending = new();

    /// <summary>True when <paramref name="entry"/> runs later in the script (tornado, deaths).</summary>
    bool Deferred(MobEntry entry)
    {
        if (entry.Name == "Tornado")
        {
            tornadoPending = true;
            return true;
        }
        if (Array.IndexOf(DeathMobs, entry.Name) >= 0)
        {
            deathPending.Add(entry.Name);
            return true;
        }
        return false;
    }

    /// <summary>The step for an entity that needs its game context, or null when there is none.</summary>
    IEnumerator ContextStep(MobEntry entry)
    {
        if (entry.Name.StartsWith("Bingbong_", StringComparison.Ordinal))
            return BingBongStep(entry.Name);
        return entry.Name switch
        {
            "ChainShootable" => ChainStep(),
            "ScoutmasterGhostOrbiter" => OrbiterStep(),
            "TiedBalloon" => BalloonStep(),
            _ => null,
        };
    }

    // ---------------------------------------------------------------- bingbong effects

    /// <summary>
    /// mob.Bingbong_*: no game code spawns these. Their only owner, the debug tool <c>BingBongPhysics</c>, maps its
    /// modes to them (<c>GetEffect</c>, BingBongPhysics.cs:64) but its <c>DoEffect</c> (:60) is empty, and nothing
    /// sets the effect's <c>bingbong</c> transform, which LateUpdate follows (BingBongForceAbilities.cs:35). The
    /// held BingBong item only talks (<c>Action_AskBingBong</c>). So the step supplies that transform the way
    /// <c>BingBongPowers</c> would (it poses itself at the camera, BingBongPowers.cs:33-34): 5 m behind the body,
    /// looking at it, which puts the body on the effect's target point (<c>TargetPos</c>, :117). The effect must
    /// follow it, push (Blow, pushes), pull (Suck) or grab the body, and remove itself after 2 s (:39-47).
    /// </summary>
    IEnumerator BingBongStep(string name)
    {
        var c = Character.localCharacter;
        yield return WaitFor(() => c.data.isGrounded, 3f);
        var forward = Flat(SandboxActions.FrontPoint(1f) - c.Center);
        var anchor = new GameObject("PeakXR.SelfTest.BingBong").transform;
        spawned.Add(anchor.gameObject);
        anchor.SetPositionAndRotation(c.Center - forward * 5f, Quaternion.LookRotation(forward));
        var go = PhotonNetwork.Instantiate(name, anchor.position, anchor.rotation, 0);
        if (go == null)
        {
            Fail("instantiate failed");
            yield break;
        }
        spawned.Add(go);
        var fx = go.GetComponent<BingBongForceAbilities>();
        if (fx == null)
        {
            Fail("no BingBongForceAbilities");
            yield break;
        }
        BingBongRef(fx) = anchor;
        var type = fx.physicsType;
        var push = type switch
        {
            BingBongPhysics.PhysicsType.Suck => -forward,
            BingBongPhysics.PhysicsType.ForceGrab => Vector3.zero,
            _ => forward,
        };
        var start = c.Center;
        float best = 0f;
        bool fell = false;
        bool followed = false;
        float t0 = Now;
        while (go != null && Now - t0 < 4f)
        {
            followed |= Vector3.Distance(go.transform.position, anchor.position) < 0.01f;
            best = Mathf.Max(best, Vector3.Dot(c.data.avarageVelocity, push));
            fell |= c.data.fallSeconds > 0f;
            yield return null;
        }
        float moved = Vector3.Dot(c.Center - start, push);
        var note =
            $"{type}: followed {followed}, peak speed along the force {best:0.00} m/s, moved {moved:0.00} m, fall {fell}, "
            + $"removed {go == null} (not spawned by the game: BingBongPhysics.DoEffect is empty)";
        if (go != null)
            Fail("not removed after removeAfterSeconds");
        if (!followed)
            Fail("did not follow its bingbong transform");
        if (push != Vector3.zero && best < 0.2f && !fell)
            Fail("no force on the body");
        Note(note);
    }

    // ---------------------------------------------------------------- chain shooter

    /// <summary>
    /// mob.ChainShootable: the chain shooter (the item whose <c>VineShooter.vinePrefab</c> is ChainShootable) fired
    /// at terrain. The game's own aim check <c>WillAttach</c> (VineShooter.cs:71-92; from the hand in VR, AimPatches)
    /// picks a heading, primary use fires on <c>OnPrimaryFinishedCast</c> (:36), which instantiates the chain and
    /// builds it with <c>ForceBuildVine_RPC</c> (:61, JungleVine.cs:251). Then the chain is grabbed:
    /// <c>GrabVineRpc</c> (CharacterVineClimbing.cs:155) sets <c>isVineClimbing</c> and <c>heldVine</c>. In VR the
    /// player's path throughout: the holding hand's trigger fires, and the free hand reaches the chain's nearest drawn
    /// point (it starts 1.5 m over the ground just ahead, VineShooter.cs:52-57) and grips it. Flat play fires with the
    /// use button and grabs through <c>JungleVine.Interact</c> (:110), named in the note as a shortcut for the
    /// look-and-press interact.
    /// </summary>
    IEnumerator ChainStep()
    {
        bool vr = VRSession.Active && VRRig.Instance != null;
        try
        {
            yield return ChainBody(vr);
        }
        finally
        {
            if (vr)
                EndHands();
        }
    }

    /// <summary>Nearest aimed spot (m) the chain step shoots at: past the chain's start 1 m ahead, with room.</summary>
    const float MinChainAim = 2f;

    /// <summary>Lowest the ground under the chain's start may lie under the feet (m): the chain hangs 1.5 m over it.</summary>
    const float MaxChainDrop = 0.5f;

    /// <summary>
    /// The game's fire builds a chain to <paramref name="to"/> from here (VineShooter.cs:49-69): it hangs from 1.5 m
    /// over the ground 1 m ahead of the aim (:52-57) and its last of ten tries hangs straight, so a clear straight path
    /// (JungleVine.CheckVinePath, JungleVine.cs:234-247) always builds. That ground lies at the feet, not down a drop
    /// a player cannot reach into. #56, run 17: flat aimed at a palm 15.7 m off with no clear path and built nothing;
    /// VR's chain hung low ahead of the beach, its nearest point 1.30 m from the eye.
    /// </summary>
    static bool ChainBuilds(Character c, Vector3 to)
    {
        Vector3 at,
            ahead;
        if (VRSession.Active && Interact.HandAim.TryHeld(out var origin, out var rotation))
        {
            at = origin;
            ahead = rotation * Vector3.forward;
        }
        else
        {
            var cam = MainCamera.instance.transform;
            at = cam.position;
            ahead = cam.forward;
        }
        var from = at - Vector3.up * 0.2f;
        if (
            Physics.Raycast(
                at + ahead,
                Vector3.down,
                out var ground,
                4f,
                HelperFunctions.LayerType.TerrainMap.ToLayerMask(),
                QueryTriggerInteraction.UseGlobal
            )
        )
        {
            if (ground.point.y < Feet(c).y - MaxChainDrop)
                return false;
            from = ground.point + Vector3.up * 1.5f;
        }
        return JungleVine.CheckVinePath(from, to, 0f, out _);
    }

    IEnumerator ChainBody(bool vr)
    {
        var prefab = FirstItem(i =>
            i.TryGetComponent<VineShooter>(out var v)
            && v.vinePrefab != null
            && v.vinePrefab.name == "ChainShootable"
        );
        if (prefab == null)
        {
            stepSkip = "no item fires ChainShootable";
            yield break;
        }
        var c = Character.localCharacter;
        yield return HoldGiven(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        var shooter = item.GetComponent<VineShooter>();
        bool left = LocalHold.ItemInLeftHand;
        if (vr)
        {
            yield return ReadyHand(left);
            // Aim level ahead: WillAttach reads the hand (AimPatches), and Turn below swings the body round.
            HeadFrame(out _, out var ahead, out _);
            Script(left).Rotation = HandLook(ahead, Vector3.up);
        }
        yield return WaitFor(() => c.data.isGrounded, 3f);

        bool aimed = false;
        RaycastHit hit = default;
        float[] pitches = VRSession.Active ? new[] { 0f } : new[] { 0f, 12f, -12f, 25f };
        // Here, then once on open ground nearby: the beach can slope away round the whole turn (run 18).
        for (int spot = 0; spot < 2 && !aimed; spot++)
        {
            if (spot > 0)
            {
                if (OpenSpotNear(Feet(c)) is not { } open)
                    break;
                yield return SettleWarp(c, open);
                yield return WaitFor(() => c.data.isGrounded, 3f);
            }
            foreach (var pitch in pitches)
            {
                for (int i = 0; i < 24 && !aimed; i++)
                {
                    Turn(c, i == 0 ? 0f : 15f, pitch);
                    yield return null;
                    yield return null;
                    // The chain hangs from 1 m ahead of the camera (VineShooter.cs:52-57): a spot nearer than that
                    // has no path to it, and the cast ends with nothing (flat run 10: a LidCollider 0.9 m off).
                    aimed =
                        shooter.WillAttach(out hit)
                        && hit.distance >= MinChainAim
                        && ChainBuilds(c, hit.point);
                }
                if (aimed)
                    break;
            }
        }
        if (!aimed)
        {
            SetupSkip(
                $"no terrain within the shooter's {shooter.maxLength:0} m and elevation window (VineShooter.cs:71-92) with a clear chain path from ground at the feet, here or on open ground nearby (grounded {c.data.isGrounded})"
            );
            yield break;
        }

        var before = Ids<JungleVine>();
        var way = WayOf(item);
        float end = Now + GameTiming.Budget(GameTiming.UseSeconds(item), 1f);
        while (Now < end && Fresh<JungleVine>(before) == null)
        {
            HoldUse(way, left);
            yield return null;
        }
        ReleaseUse(way, left);
        var vine = Fresh<JungleVine>(before);
        if (vine == null)
        {
            Fail($"no chain after the cast at {hit.collider.name} {hit.distance:0.0} m");
            yield break;
        }
        spawned.Add(vine.gameObject);
        int colliders = vine.colliderRoot != null ? vine.colliderRoot.childCount : 0;
        yield return Wait(0.5f);

        yield return WaitFor(() => c.refs.vineClimbing.canInteractVine, 1f);
        string grab;
        if (vr)
        {
            bool free = !left;
            // A player walks up to the chain before grabbing it; run 48's nearest point was 1.65 m out. The spot is
            // the one the hand will take (away from the face and the launcher hand): run 57 walked up to the nearest
            // point, then that spot sat 0.95 m out. Twice at most, as the launcher hand moves with the body.
            for (int walk = 0; walk < 2; walk++)
            {
                var near = NearestVineSpot(
                    vine,
                    VRRig.Instance.Head.position,
                    VRRig.Instance.Hand(left).position
                );
                var gap = near - VRRig.Instance.Head.position;
                gap.y = 0f;
                if (
                    gap.magnitude <= 0.6f
                    || !Terrain(
                        near - gap.normalized * 0.5f + Vector3.up * 2f,
                        Vector3.down,
                        6f,
                        out var ground
                    )
                    // Not down a drop either (#56): a player walks up on the ground they stand on.
                    || ground.point.y < Feet(c).y - MaxChainDrop
                )
                    break;
                warpedForProp = true;
                // The centre, not the feet, over the ground (#246).
                SandboxActions.Warp(c, CentreOver(c, ground.point + Vector3.up * 0.1f));
                yield return Wait(0.5f);
                yield return WaitFor(() => !c.warping, 3f);
                yield return Wait(1f);
            }
            // Away from the face and from the launcher in the other hand, so the grip lands on the chain.
            var spot = NearestVineSpot(
                vine,
                VRRig.Instance.Head.position,
                VRRig.Instance.Hand(left).position
            );
            yield return MoveTo(free, () => spot, 0.5f);
            if (OverReach(free) is { } far)
            {
                Fail($"the chain's nearest point is out of reach: {far}");
                yield break;
            }
            yield return GripTo(free, 1f, 0.1f);
            grab = F(
                $"the {(free ? "left" : "right")} hand gripped the chain {Vector3.Distance(VRRig.Instance.Head.position, spot):0.00} m from the eye"
            );
        }
        else
        {
            vine.Interact(c);
            grab =
                "shortcut: flat grab through JungleVine.Interact, not the look-and-press interact";
        }
        yield return WaitFor(() => c.data.isVineClimbing && c.data.heldVine == vine, 2f);
        bool climbing = c.data.isVineClimbing && c.data.heldVine == vine;
        yield return Shot("05-mob-ChainShootable");
        if (vr)
            yield return GripTo(!left, 0f, 0.1f);
        yield return WaitFor(() => !c.data.isVineClimbing, 1f);
        if (c.data.isVineClimbing)
            c.refs.vineClimbing.Stop();
        yield return Wait(1f);
        yield return DropHeld();
        EmptyHotbar(c);

        var note =
            $"{vine.name} {hit.distance:0.0} m to {hit.collider.name}, fired by {UseWayText(way)}, {colliders} colliders; {grab}, climbing {climbing}";
        if (colliders == 0)
            Fail("chain built no colliders (JungleVine.ForceBuildVine, JungleVine.cs:256)");
        if (!climbing)
            Fail(
                "grabbing the chain did not start a vine climb"
                    + (vr ? "; " + PeakXR.Interact.PhysicalInteraction.LastGripNote : "")
            );
        Note(note);
    }

    /// <summary>The vine's point nearest <paramref name="eye"/>, skipping points in the face (under 0.3 m) and,
    /// with <paramref name="avoid"/>, within 0.45 m of it: run 49's free hand gripped the chain beside the held
    /// launcher, and the grip read as a second hand on the launcher instead of the chain.</summary>
    static Vector3 NearestVineSpot(JungleVine vine, Vector3 eye, Vector3? avoid)
    {
        Vector3? best = null;
        var nearest = vine.GetPosition(0f, 1, 1);
        for (int i = 0; i <= 50; i++)
        {
            var p = vine.GetPosition(i / 50f, 1, 1);
            if ((p - eye).sqrMagnitude < (nearest - eye).sqrMagnitude)
                nearest = p;
            bool clear =
                (p - eye).sqrMagnitude >= 0.3f * 0.3f
                && (avoid is not { } a || (p - a).sqrMagnitude >= 0.45f * 0.45f);
            if (clear && (best is not { } b || (p - eye).sqrMagnitude < (b - eye).sqrMagnitude))
                best = p;
        }
        return (best ?? nearest) + Vector3.down * vine.colliderOffset;
    }

    /// <summary>Turns the view: the rig in VR, the look values in flat play (CharacterMovement.cs:287-289).</summary>
    static void Turn(Character c, float yaw, float pitch)
    {
        if (VRSession.Active && VRRig.Instance != null)
        {
            VRRig.Instance.RotateYaw(yaw);
            return;
        }
        c.data.lookValues = new Vector2(c.data.lookValues.x + yaw, pitch);
    }

    // ---------------------------------------------------------------- orbiter, balloon

    /// <summary>
    /// mob.ScoutmasterGhostOrbiter: the soul pillar's own call as master (ScoutmasterSoulPillar.cs:176-178),
    /// <c>SetOrbitCharacter</c> (ScoutmasterGhostOrbiter.cs:50) with the local character. Spawned 4 m off rather
    /// than on the body, so following it (:22-33) shows.
    /// </summary>
    IEnumerator OrbiterStep()
    {
        var c = Character.localCharacter;
        var go = PhotonNetwork.Instantiate(
            "ScoutmasterGhostOrbiter",
            SandboxActions.FrontPoint(4f) + Vector3.up * 2f,
            Quaternion.identity,
            0
        );
        if (go == null)
        {
            Fail("instantiate failed");
            yield break;
        }
        spawned.Add(go);
        var orbiter = go.GetComponent<global::Peak.ScoutmasterGhostOrbiter>();
        if (orbiter == null)
        {
            Fail("no ScoutmasterGhostOrbiter");
            yield break;
        }
        float from = Vector3.Distance(go.transform.position, c.Center);
        orbiter.SetOrbitCharacter(c);
        yield return Wait(2f);
        float to = Vector3.Distance(go.transform.position, c.Center);
        yield return Shot("05-mob-ScoutmasterGhostOrbiter");
        if (to > 1f)
            Fail("did not follow the character");
        Note($"distance to the player {from:0.0} m, after 2 s {to:0.00} m");
    }

    /// <summary>
    /// mob.TiedBalloon: a balloon item (the one with <c>Action_Balloon</c>) used from the hand. Its action ties
    /// balloons through <c>CharacterBalloons.TieNewBalloon</c> (Action_Balloon.cs:5-19, CharacterBalloons.cs:99-101),
    /// which runs <c>TiedBalloon.Init</c> (TiedBalloon.cs:36). Each one counts in <c>currentBalloonCount</c>; then
    /// they are popped the game's way (<c>Pop</c>, :89), which unties them. In VR it is blown up as a player does,
    /// raised to the mouth (interact.physical's Inflate route) or with the holding hand's trigger when
    /// <c>Interaction.EatAtMouth</c> is off; flat play uses the use button.
    /// </summary>
    IEnumerator BalloonStep()
    {
        bool vr = VRSession.Active && VRRig.Instance != null;
        try
        {
            yield return BalloonBody(vr);
        }
        finally
        {
            if (vr)
                EndHands();
        }
    }

    IEnumerator BalloonBody(bool vr)
    {
        var prefab = FirstItem(i => i.GetComponent<Action_Balloon>() != null);
        if (prefab == null)
        {
            stepSkip = "no item with Action_Balloon";
            yield break;
        }
        var c = Character.localCharacter;
        var before = Ids<TiedBalloon>();
        yield return HoldGiven(prefab);
        if (!stepOk)
            yield break;
        var balloon = HeldItem();
        bool hand = LocalHold.ItemInLeftHand;
        var way = WayOf(balloon);
        if (vr)
            yield return ReadyHand(hand);
        float end = Now + GameTiming.Budget(GameTiming.UseSeconds(balloon), 1.5f);
        while (Now < end && Fresh<TiedBalloon>(before) == null)
        {
            HoldUse(way, hand);
            yield return null;
        }
        ReleaseUse(way, hand);
        yield return Wait(1f);
        var balloons = c.refs.balloons;
        int tied = balloons.currentBalloonCount - balloons.heldBalloonCount;
        var first = Fresh<TiedBalloon>(before);
        // Captured before popping: Pop destroys the balloon, after which `first == null` is true.
        bool found = first != null;
        float distance = found ? Vector3.Distance(first.transform.position, c.Center) : -1f;
        yield return Shot("05-mob-TiedBalloon");
        foreach (var b in FindObjectsByType<TiedBalloon>(FindObjectsSortMode.None))
        {
            if (!before.Contains(b.GetInstanceID()))
            {
                spawned.Add(b.gameObject);
                b.Pop();
            }
        }
        yield return Wait(0.5f);
        int left = balloons.currentBalloonCount - balloons.heldBalloonCount;
        if (!found || tied < 1)
            Fail("no balloon tied to the character");
        else if (left > 0)
            Fail("popped balloons still counted");
        Note(
            $"{prefab.name}: blown up by {UseWayText(way)}, {tied} tied, first {distance:0.0} m from the body, {left} after popping"
        );
        yield return DropHeld();
    }

    /// <summary>Empty hands, then the item from <c>GameUtils.InstantiateAndGrab</c> in hand.</summary>
    IEnumerator HoldGiven(Item prefab)
    {
        yield return DropHeld();
        if (!stepOk)
            yield break;
        if (!SandboxActions.GiveItem(prefab))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        yield return Until(() => Holding(prefab), 5f, prefab.name + " not in hand");
        if (stepOk)
            spawned.Add(HeldItem().gameObject);
    }

    // ---------------------------------------------------------------- tornado

    /// <summary>After a segment jump: mob.Tornado once a segment with a running <c>TornadoSpawner</c> is active.
    /// Only after a jump that passed: one that threw midway (VR run 27) left the segment just switched on, its
    /// spawner's <c>Start</c> (TornadoSpawner.cs:20-23, which sets <c>view</c>) not yet run, so <c>SpawnTornado</c>
    /// threw on <c>view.ViewID</c> after instantiating a tornado with no targets (Tornado.PickTarget NRE spam).</summary>
    IEnumerator TornadoIfHere()
    {
        if (!tornadoPending || !stepOk)
            yield break;
        TornadoSpawner spawner = null;
        foreach (var s in FindObjectsByType<TornadoSpawner>(FindObjectsSortMode.None))
        {
            if (s.isActiveAndEnabled && s.GetComponent<PhotonView>() != null)
                spawner = s;
            else
                tornadoSpawnerOff = true;
        }
        if (spawner == null)
            yield break;
        tornadoPending = false;
        var home = StandUnder(Character.localCharacter.Center);
        yield return Run("mob.Tornado", 60f, TornadoStep(spawner));
        Safe("mob.despawn", Despawn);
        yield return Wait(2f);
        Recover();
        yield return Guard(WarpTo(home), Now + 8f, _ => { });
        warpedForProp = false;
    }

    /// <summary>Records mob.Tornado as SKIP when no segment had a running spawner.</summary>
    void TornadoNotFound(string where)
    {
        if (!tornadoPending)
            return;
        tornadoPending = false;
        Skip(
            "mob.Tornado",
            tornadoSpawnerOff
                ? "the TornadoSpawner is disabled (RunSettings Hazard_Tornado 0, TornadoSpawner.cs:25)"
                : $"no segment of {where} has a TornadoSpawner, the only spawn path (TornadoSpawner.cs:43-46)"
        );
    }

    /// <summary>
    /// mob.Tornado when today's map had no spawner: a Mesa level (biome id letter 'M', TodaysBiomes.cs:58) is loaded
    /// the game's way, back to the airport as after the peak (MapHandler.cs:662-664), the console map picker
    /// <c>MapDebugUI.SetMapNumber</c> (MapDebugUI.cs:145-149, read by the kiosk at AirportCheckInKiosk.cs:142) and
    /// the kiosk. Then the segments are jumped until one has a running spawner. Last in the script: the run ends
    /// on that level, so nothing needs the old map back; the level offset is restored.
    /// </summary>
    IEnumerator TornadoTrip()
    {
        if (!tornadoPending || tornadoSpawnerOff)
        {
            TornadoNotFound("this map");
            yield break;
        }
        int level = LevelWithBiome('M', out string where);
        if (level < 0)
        {
            TornadoNotFound("this map, and no other level has the Mesa biome (MapBaker.BiomeIDs)");
            yield break;
        }
        where = "Mesa " + where;
        int offset = NextLevelService.debugLevelIndexOffset;
        yield return Run("08-mesa-level", 480f, BiomeLevel(level, "08-mesa-level", where));
        NextLevelService.debugLevelIndexOffset = offset;
        if (!Ready || Singleton<MapHandler>.Instance == null)
        {
            TornadoNotFound(where + " (it did not load)");
            yield break;
        }
        SandboxActions.SetGodMode(true);
        // Mesa takes Alpine's place; try that segment first.
        foreach (var segment in new[] { Segment.Alpine, Segment.Tropics, Segment.Caldera })
        {
            if (Singleton<MapHandler>.Instance.GetCurrentSegment() != segment)
                yield return Run("08-mesa-" + segment, 120f, Jump(segment, "08-mesa-" + segment));
            yield return TornadoIfHere();
            yield return AstronomyIfMesa();
            if (!tornadoPending)
                yield break;
        }
        TornadoNotFound(where);
    }

    /// <summary>A level other than the loaded one whose biome ids (<c>MapBaker.BiomeIDs</c>, the letters TodaysBiomes.cs:47-66
    /// reads: 'A' Alpine, 'M' Mesa) contain <paramref name="letter"/>, with <paramref name="where"/> naming it; -1 when
    /// none does.</summary>
    static int LevelWithBiome(char letter, out string where)
    {
        where = null;
        var baker = SingletonAsset<MapBaker>.Instance;
        var service = GameHandler.GetService<NextLevelService>();
        int count = baker != null ? baker.ScenePaths.Length : 0;
        int current =
            count > 0
                ? (service.NextLevelIndexOrFallback + NextLevelService.debugLevelIndexOffset)
                    % count
                : -1;
        for (int i = 0; i < count && i < baker.BiomeIDs.Count; i++)
        {
            if (i != current && baker.BiomeIDs[i].Contains(letter, StringComparison.Ordinal))
            {
                where = $"level {i} {baker.GetLevel(i)} ({baker.BiomeIDs[i]})";
                return i;
            }
        }
        return -1;
    }

    /// <summary>Loads level <paramref name="level"/> the game's way (see <see cref="TornadoTrip"/>) as step
    /// <paramref name="id"/>, its shot named after it. The caller puts <c>debugLevelIndexOffset</c> back.</summary>
    IEnumerator BiomeLevel(int level, string id, string where)
    {
        yield return BackToAirport();
        if (!stepOk)
            yield break;
        yield return Wait(4f);
        MapDebugUI.SetMapNumber(level);
        yield return Level(id);
        Note(where);
    }

    /// <summary>Loads the airport from a level, the way the game does after the peak (MapHandler.cs:662-664).</summary>
    IEnumerator BackToAirport()
    {
        GameHandler.AddStatus<SceneSwitchingStatus>(new SceneSwitchingStatus());
        var loading = RetrievableResourceSingleton<LoadingScreenHandler>.Instance;
        loading.Load(
            LoadingScreen.LoadingScreenType.Basic,
            null,
            loading.LoadSceneProcess("Airport", networked: true, yieldForCharacterSpawn: true, 1f)
        );
        yield return Until(() => InScene("Airport") && Ready, 170f, "airport not ready");
    }

    /// <summary>
    /// mob.Tornado: the spawner's own spawn, early (<c>SpawnTornado</c>, TornadoSpawner.cs:43-46, which its Update
    /// calls when the 30-300 s timer runs out, :30-41): Instantiate plus <c>RPCA_InitTornado</c> with the spawner's
    /// view. It must travel to its <c>TornadoPoints</c> targets (Tornado.cs:112-149) and, with the player warped
    /// beside it, catch them (<c>RPCA_CaptureCharacter</c>, :311, from AttractCharacters :279-308). In VR the
    /// capture pulses comfort.events' vignette (ComfortEventsPatches.TornadoCapture).
    /// </summary>
    IEnumerator TornadoStep(TornadoSpawner spawner)
    {
        var c = Character.localCharacter;
        var before = Ids<Tornado>();
        Exception threw = null;
        try
        {
            SpawnTornadoMethod.Invoke(spawner, null);
        }
        catch (TargetInvocationException e)
        {
            threw = e.InnerException ?? e;
        }
        if (threw != null)
        {
            // Instantiate ran before the RPC argument threw: remove the tornado it left with no targets.
            var stray = Fresh<Tornado>(before);
            if (stray != null)
                spawned.Add(stray.gameObject);
            Fail($"SpawnTornado threw {threw.GetType().Name}: {threw.Message}");
            yield break;
        }
        yield return WaitFor(() => Fresh<Tornado>(before) != null, 2f);
        var tornado = Fresh<Tornado>(before);
        if (tornado == null)
        {
            Fail("SpawnTornado made no tornado");
            yield break;
        }
        spawned.Add(tornado.gameObject);
        var p0 = tornado.transform.position;
        yield return Wait(4f);
        if (tornado == null)
        {
            Fail("gone within 4 s");
            yield break;
        }
        float moved = FlatDistance(tornado.transform.position, p0);

        bool caught = false;
        float vignette = 0f;
        float nextWarp = 0f;
        float end = Now + 20f;
        while (Now < end && !caught && tornado != null)
        {
            if (Now >= nextWarp)
            {
                nextWarp = Now + 2f;
                var t = tornado.transform.position;
                var stand = StandUnder(t + Flat(c.Center - t) * 3f + Vector3.up * 3f);
                SandboxActions.Warp(c, stand);
            }
            caught = TornadoCaughtRef(tornado).Contains(c);
            // Only from the capture on: the test's own warps beside the tornado can pulse the vignette too.
            if (caught)
                vignette = Mathf.Max(vignette, ComfortEventsRuntime.VignetteBoost);
            yield return null;
        }
        float y0 = c.Center.y;
        float lift = 0f;
        float hold = Now + 2f;
        bool shot = false;
        while (caught && tornado != null && Now < hold)
        {
            lift = Mathf.Max(lift, c.Center.y - y0);
            vignette = Mathf.Max(vignette, ComfortEventsRuntime.VignetteBoost);
            // The test's own warps beside the tornado black the view for a moment (ui.runflow warp fade).
            if (!shot && FadeView.Alpha < 0.01f)
            {
                shot = true;
                yield return Shot("05-mob-Tornado");
            }
            yield return null;
        }
        if (caught && !shot)
            yield return ShotWhenClear("05-mob-Tornado", 0f);
        var note =
            $"moved {moved:0.0} m in 4 s, caught {caught}, lifted {lift:0.0} m"
            + (VRSession.Active ? $", vignette peak {vignette:0.00}" : "");
        if (moved < 1f)
            Fail("the tornado did not move");
        if (!caught)
            Fail("never caught the player");
        else if (VRSession.Active && vignette <= 0f)
            Fail("no comfort vignette while caught");
        Note(note);
    }

    // ---------------------------------------------------------------- deaths

    /// <summary>
    /// The death steps, last in the script. Each kills the solo player through the game's own path and revives
    /// them with the game's revive RPC. A solo death ends the run at once (<c>CheckEndGame</c>, Character.cs:878,
    /// then <c>RPCEndGame</c> :933 deletes the quicksave and opens the end screen), so <see cref="SelfTestEndGamePatch"/>
    /// holds that back for the step. God mode is off meanwhile: its tick clears petrify.
    /// </summary>
    IEnumerator DeathSteps()
    {
        foreach (var mob in DeathMobs)
        {
            var c = Character.localCharacter;
            if (!deathPending.Contains(mob) || c == null)
                continue;
            var home = StandUnder(c.Center);
            yield return DropHeld();
            SnapshotItems();
            var skeletons = Ids<Skelleton>();
            SandboxActions.SetGodMode(false);
            SelfTestEndGamePatch.Hold = true;
            IEnumerator body = mob switch
            {
                "MushroomZombie_Player" => ZombieStep(home),
                "PetrifiedScout" => PetrifyStep(home),
                _ => GhostStep(home),
            };
            yield return Run("mob." + mob, 40f, body);
            yield return Guard(
                ReviveIfDead(home),
                Now + 8f,
                e =>
                    Plugin.Log.LogWarning($"[selftest] mob.{mob} revive: {e?.Message ?? "timeout"}")
            );
            Safe("mob.despawn", Despawn);
            Safe("death.sweep", SweepNewItems);
            Safe("death.skeletons", () => DestroyFresh<Skelleton>(skeletons));
            SelfTestEndGamePatch.Hold = false;
            SandboxActions.SetGodMode(true);
            yield return Wait(1f);
        }
    }

    /// <summary>
    /// mob.MushroomZombie_Player: the console <c>Character.Zombify</c> (Character.cs:829) sends <c>RPCA_Zombify</c>
    /// (:845), the RPC the game's spore death sends (:603-609); as master it spawns the zombie and <c>RPC_Arise</c>
    /// (:851, MushroomZombie.cs:344), which runs <c>FinishZombifying</c> (Character.cs:857). The revive must then
    /// remove the zombie (MushroomZombie.cs:417).
    /// <para>Half a second after it rose the zombie was 5 m under the segment's floor, then 13 m down (#340, b61), though
    /// the same floor holds the statue. It rises in the player's own pose while the player is still there
    /// (MushroomZombie.cs:352-361; the warp away waits a physics step, Character.cs:1932), so the two bodies most likely
    /// push each other apart and it through the one-sided mesh. A thick box under the floor holds it.</para>
    /// </summary>
    IEnumerator ZombieStep(Vector3 home)
    {
        var c = Character.localCharacter;
        var before = Ids<MushroomZombie>();
        // Solo, the game removes the zombie in the frame it rises: the dead player's body is parked 5 km away, and
        // ZombieManager.Update drops a zombie with no player within 100 m (MushroomZombie.ReadyToDisable). Held off, so
        // that there is one to see and for the revive to remove.
        var culling = ZombieManager.Instance;
        culling.enabled = false;
        var slab = ZombieFloor(home);
        try
        {
            Character.Zombify();
            yield return Until(
                () => Fresh<MushroomZombie>(before) != null && c.data.dead && c.data.zombified,
                5f,
                "no zombie, or the player not zombified"
            );
            if (!stepOk)
                yield break;
            var zombie = Fresh<MushroomZombie>(before);
            spawned.Add(zombie.gameObject);
            yield return Wait(3f);
            if (zombie == null)
            {
                Fail("the zombie was gone before the revive");
                yield break;
            }
            // Before the revive, which removes the zombie and blacks the view for its warp.
            var at = zombie.GetComponent<Character>().Center;
            yield return ShotAt("05-mob-MushroomZombie_Player", at, 2.5f);
            // Against the ground where it is now: it walks and rolls off down a slope (1.7 m in the Kiln's pipe).
            slab.SetActive(false);
            var above = new Vector3(at.x, Mathf.Max(at.y, home.y) + 1f, at.z);
            float ground = GroundBelow(above, 50f);
            float over = ground < 0f ? float.NaN : at.y - (above.y - ground);
            if (!(over > -0.3f))
                Fail(
                    F(
                        $"the zombie is {over:0.0} m over the ground at its place (NaN: none there): the shot cannot show it standing"
                    )
                );
            ReviveAt(c, home);
            yield return Until(
                () => !c.data.dead && zombie == null,
                5f,
                "the revived player's zombie was not removed"
            );
            yield return FadeClears("the revive");
            Note(
                F(
                    $"zombie {over:0.0} m over the ground at its place 3 s after it rose, {at.y - home.y:0.0} m from where it rose, {(zombie == null ? "removed" : "still there")} after the revive"
                )
            );
        }
        finally
        {
            UnityEngine.Object.Destroy(slab);
            if (culling != null)
                culling.enabled = true;
        }
    }

    /// <summary>An unseen Map-layer box 4 m across and 4 m deep, its top on the ground under <paramref name="home"/>
    /// (<see cref="StandUnder"/> stands 0.1 m over it). A body pushed into a box comes back out of its top; one pushed
    /// through a terrain mesh falls on.</summary>
    static GameObject ZombieFloor(Vector3 home)
    {
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        slab.name = "PeakXR_TestZombieFloor";
        slab.layer = LayerMask.NameToLayer("Map");
        slab.GetComponent<Renderer>().enabled = false;
        slab.transform.localScale = Vector3.one * 4f;
        slab.transform.position = home + Vector3.down * 2.1f;
        return slab;
    }

    /// <summary>
    /// mob.PetrifiedScout: petrify at 100 (the console <c>PetrifyFully</c>, CharacterAfflictions.cs:1348) and
    /// <c>Character.Die</c> (Character.cs:695): <c>RPCA_Die</c> (:764) takes <c>SpawnSkeletonOnDeath</c> (:806) to
    /// <c>SpawnStatue</c> (:823-825). Only a hard landing removes one (<c>PetrifiedScoutCollision</c>); else the step does.
    /// </summary>
    IEnumerator PetrifyStep(Vector3 home)
    {
        var c = Character.localCharacter;
        var before = Ids<global::Peak.PetrifiedScout>();
        c.data.SetPetrify(100);
        Character.Die();
        yield return Until(
            () => Fresh<global::Peak.PetrifiedScout>(before) != null && c.data.dead,
            5f,
            "no statue, or the player not dead"
        );
        if (!stepOk)
            yield break;
        var statue = Fresh<global::Peak.PetrifiedScout>(before);
        string statueName = statue.name;
        spawned.Add(statue.gameObject);
        yield return Wait(3f);
        // A hard landing may have broken it already. The hip, since the game places the body's parts and not the root.
        yield return ShotAt(
            "05-mob-PetrifiedScout",
            statue != null ? statue.hip.position : home,
            2.5f
        );
        ReviveAt(c, home);
        yield return Until(
            () => !c.data.dead && !c.data.shouldPetrify,
            5f,
            "the player not revived and un-petrified"
        );
        yield return FadeClears("the revive");
        // Landing hard on terrain breaks a statue (PetrifiedScoutCollision.cs:19-20): the game working, nothing to judge.
        Note(
            statue != null
                ? $"statue {statueName} at {Vector3.Distance(statue.hip.position, home):0.0} m"
                : $"statue {statueName} broke on landing, as the game's own collision does"
        );
    }

    /// <summary>
    /// mob.PlayerGhost: <c>Character.Die</c> (Character.cs:695); while the dead player can still be spectated (5 s,
    /// CharacterData.cs:324-334), <c>MainCameraMovement.Spectate</c> spawns the ghost (MainCameraMovement.cs:146).
    /// Solo, the spectated character is the player's own body. In VR the rig takes the spectate view and fades;
    /// ui.spatial's nameplate shows only for a friend (SpatialRuntime <c>wantSpectate</c>), so solo it must stay
    /// off. The revive must remove the ghost (<c>StopSpectating</c>, :120) and clear the fade.
    /// </summary>
    IEnumerator GhostStep(Vector3 home)
    {
        var c = Character.localCharacter;
        Character.Die();
        yield return Until(() => c.Ghost != null, 5f, "no PlayerGhost while dead");
        if (!stepOk)
            yield break;
        bool spectating = MainCameraMovement.IsSpectating;
        var spec = MainCameraMovement.specCharacter;
        float fade = 0f;
        bool plate = false;
        float t0 = Now;
        while (Now - t0 < 1.5f)
        {
            fade = Mathf.Max(fade, VRFade.Target);
            plate |= SpectateView.ClaimsStatus;
            yield return null;
        }
        yield return Shot("05-mob-PlayerGhost");
        // Where the spectate view stands: near where the body fell, never out at the parked body (Character.DeathPos).
        string view = "";
        bool onBody = false;
        for (
            var t =
                GUIManager.instance != null && GUIManager.instance.spectatingNameText != null
                    ? GUIManager.instance.spectatingNameText.transform
                    : null;
            t != null && !onBody;
            t = t.parent
        )
            onBody = t.name == "PeakXR_SpectatePlate";
        if (VRSession.Active && VRRig.Instance != null && VRRig.Instance.Head != null)
        {
            var eye = VRRig.Instance.Head.position;
            float fromFall = Vector3.Distance(eye, c.VirtualCenter);
            view = $", eye {fromFall:0.0} m from where the body fell, label on the body {onBody}";
            // The game's spectate camera stays within its 5 m zoom and 0.5 m lift of the body
            // (MainCameraMovement.cs:35,172); 1 m more for where the body lies against where it fell.
            if (fromFall > 6.5f)
                Fail($"spectate view {fromFall:0.0} m from where the body fell");
            if (spectating && SpatialFeature.Settings.SpectateOnPlayer.Value && !onBody)
                Fail("'spectating' label still on the HUD, not over the body");
        }
        var ghost = c.Ghost;
        ReviveAt(c, home);
        yield return Until(
            () => !c.data.dead && c.Ghost == null && ghost == null,
            5f,
            "the ghost was not removed after the revive"
        );
        string vr = "";
        if (VRSession.Active)
        {
            yield return WaitFor(() => VRFade.Target <= 0f, 10f);
            vr =
                $"; VR fade peak {fade:0.00}, after revive {VRFade.Target:0.00}, nameplate {plate}";
            if (VRFade.Target > 0f)
                Fail("VRFade.Target stuck after the revive");
            if (plate != (spec != null && spec != c))
                Fail("your own status bar taken onto your own body's nameplate");
        }
        if (!spectating)
            Fail("not spectating while dead");
        Note(
            $"spectating {spectating} {(spec == c ? "self" : spec != null ? spec.name : "nobody")}{view}{vr}"
        );
    }

    static IEnumerator ReviveIfDead(Vector3 home)
    {
        var c = Character.localCharacter;
        if (c == null || !(c.data.dead || c.data.fullyPassedOut))
            yield break;
        ReviveAt(c, home);
        yield return WaitFor(() => !c.data.dead, 3f);
    }

    /// <summary>The game's revive RPC (Character.cs:1842) as the console <c>Character.Revive</c> (:1806) sends it,
    /// at the step's start and without the revive curse.</summary>
    static void ReviveAt(Character c, Vector3 at)
    {
        c.data.SetPetrify(0);
        c.photonView.RPC("RPCA_ReviveAtPosition", RpcTarget.All, at, false, -1);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The step's details, set after its verdict: appended to a failure reason instead of replacing it.</summary>
    void Note(string note) => stepNote = stepOk || stepNote == null ? note : stepNote + ": " + note;

    static HashSet<int> Ids<T>()
        where T : Component
    {
        var set = new HashSet<int>();
        foreach (var it in FindObjectsByType<T>(FindObjectsSortMode.None))
            set.Add(it.GetInstanceID());
        return set;
    }

    /// <summary>An instance of <typeparamref name="T"/> that is not in <paramref name="before"/>.</summary>
    static T Fresh<T>(HashSet<int> before)
        where T : Component
    {
        foreach (var it in FindObjectsByType<T>(FindObjectsSortMode.None))
        {
            if (!before.Contains(it.GetInstanceID()))
                return it;
        }
        return null;
    }

    static void DestroyFresh<T>(HashSet<int> before)
        where T : Component
    {
        foreach (var it in FindObjectsByType<T>(FindObjectsSortMode.None))
        {
            if (!before.Contains(it.GetInstanceID()))
                Destroy(it.gameObject);
        }
    }

    static Item FirstItem(Func<Item, bool> ok)
    {
        foreach (var it in SandboxActions.Items)
        {
            if (ok(it))
                return it;
        }
        return null;
    }

    /// <summary>The ground under <paramref name="p"/>, as <c>WarpPlayerRPC</c> wants it.</summary>
    static Vector3 StandUnder(Vector3 p) =>
        Terrain(p + Vector3.up * 2f, Vector3.down, 12f, out var hit)
            ? hit.point + Vector3.up * 0.1f
            : p;
}
