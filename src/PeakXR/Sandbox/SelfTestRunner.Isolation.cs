using System.Collections;
using System.Collections.Generic;
using Peak;
using Peak.Island;
using PeakXR.Framework;
using Photon.Pun;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>
/// Keeps each <c>mob.*</c> step to its own effect (a blind or an AOE from one mob used to carry into every later
/// step), asks plain spawns for a minimal sign of life, and checks where a segment jump puts the player.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Mob names (substrings) of the spawn-check families: ropes and anchors, flags and placed props, which
    /// do not move or target anyone, so <see cref="SpawnAssert"/> judges their own state instead.</summary>
    static readonly string[] SpawnFamilies = { "Flag_", "Rope", "_Placed" };

    /// <summary>A free rope's length the step gives it, as <c>SpawnRope</c> gives an anchor's (RopeAnchorWithRope.cs:34):
    /// <c>Segments</c> starts at 0 and <c>Rope.Update</c> keeps at least 1 (Rope.cs:131).</summary>
    const int FreeRopeSegments = 10;

    enum SpawnFamily
    {
        None,
        AnchorRope,
        FreeRope,
        Flag,
        Placed,
    }

    SpawnFamily spawnFamily;
    RopeAnchorWithRope spawnAnchor;
    Rope spawnRope;
    float spawnMeanY;
    Vector3 spawnPos;
    string spawnSetupNote;

    HashSet<int> aoeBefore = new();
    HashSet<int> fieldsBefore = new();
    HashSet<int> linesBefore = new();

    /// <summary>The ropes, rope anchors and vines (the chain shooter's chain) in the world, for <see cref="ClearFreshLines"/>.</summary>
    static HashSet<int> LineIds()
    {
        var ids = Ids<Rope>();
        ids.UnionWith(Ids<RopeAnchor>());
        ids.UnionWith(Ids<JungleVine>());
        return ids;
    }

    /// <summary>
    /// After a use row: the ropes, anchors and chains it made that never reached <c>spawned</c>. They are Photon objects
    /// of their own (RopeShooter.cs:104 instantiates the anchor, RopeAnchorWithRope.cs:31 its rope as a root of its own,
    /// VineShooter.cs:61 the chain). Left hanging ahead of the home spot, a later empty fist could grab one (#281). A
    /// rope still in its spool is skipped: the spool clears it (RopeSpool.cs:85-90). The ropes a row kept in <c>spawned</c>
    /// (KeepRope, SpoolUse) are skipped too: <c>PhotonNetwork.Destroy</c> deactivates what it removes at once, and
    /// <c>FindObjectsByType</c> finds no inactive object. Logged, since which row left one is unproven.
    /// </summary>
    void ClearFreshLines(string row)
    {
        int n = 0;
        foreach (var rope in FindObjectsByType<Rope>(FindObjectsSortMode.None))
            if (
                !linesBefore.Contains(rope.GetInstanceID())
                && rope.attachmenState != Rope.ATTACHMENT.inSpool
            )
            {
                DespawnOne(rope.gameObject);
                n++;
            }
        foreach (var anchor in FindObjectsByType<RopeAnchor>(FindObjectsSortMode.None))
            if (!linesBefore.Contains(anchor.GetInstanceID()))
            {
                DespawnOne(anchor.gameObject);
                n++;
            }
        foreach (var vine in FindObjectsByType<JungleVine>(FindObjectsSortMode.None))
            if (!linesBefore.Contains(vine.GetInstanceID()))
            {
                DespawnOne(vine.gameObject);
                n++;
            }
        if (n > 0)
            Plugin.Log.LogInfo($"[selftest] {row}: removed {n} rope(s) and chain(s) it left");
    }

    /// <summary>Clears the player's statuses, afflictions and screen statuses, then fails the step if the player is
    /// still blinded when it starts.</summary>
    IEnumerator Isolated(IEnumerator body)
    {
        var c = Character.localCharacter;
        SandboxActions.ClearAll(c);
        aoeBefore = Ids<AOE>();
        fieldsBefore = Ids<GhostBallExplosionField>();
        SnapshotItems();
        // IllegalScreenEffect.Update clears isBlind on its next frame (IllegalScreenEffect.cs:58-62).
        yield return null;
        yield return null;
        if (c != null && c.data.isBlind)
        {
            Fail("player blinded before the step started");
            yield break;
        }
        yield return body;
    }

    /// <summary>After a mob step: effects and items it left in the world, and what it left on the player.</summary>
    void ClearLeftovers()
    {
        DestroyFresh<AOE>(aoeBefore);
        DestroyFresh<GhostBallExplosionField>(fieldsBefore);
        SweepNewItems();
        SandboxActions.ClearAll(Character.localCharacter);
    }

    /// <summary>
    /// A plain spawn watched for 3 s, or for the game time its sign needs (<see cref="GameTiming"/>). It passes on
    /// any sign the game ran it: it moved or came closer, it targeted
    /// the player (<c>BeeSwarm.currentAggroCharacter</c>, BeeSwarm.cs:22; <c>MushroomZombie._currentTarget</c>,
    /// MushroomZombie.cs:30), it blinded the player, it grew (a vine or an AOE: renderer bounds alone also grow
    /// with an animated rig or particles), or it removed itself, which counts only for a prefab built to (it holds
    /// <c>RemoveAfterSeconds</c> or <c>DestroyAfterTime</c>, or is an explosion); any other mob that vanishes fails.
    /// Ropes, anchors, flags and placed props (<see cref="SpawnFamilies"/>) are judged on their own state instead
    /// (<see cref="SpawnSetup"/>, <see cref="SpawnAssert"/>), and SKIP as "spawn only" when their family has no
    /// check. Each mob gets a first-person <c>spawned</c> shot of its first frame, and the note counts the ropes in the
    /// world when it spawned, so one <c>mob.despawn</c> left behind shows on the next rope step. A mob that is a <c>Character</c> is tracked by its torso (<c>Character.Center</c>): its root stays
    /// where it spawned while the ragdoll walks. The Scoutmaster and the bee swarm get the context they act in
    /// (<see cref="StageMob"/>) and must come for the player. A bubble (<c>AntiSphere</c>) stands still and lifts what
    /// is in it, so it is judged on that: an Apple spawned inside must enter its <c>ACTIVE_ITEMS</c> and rise
    /// (AntiSphere.cs:77, :147; #126).
    /// A level zombie sleeps until a player within 30 m looks at it (MushroomZombie.cs:517), gets up for 5 s
    /// (MushroomZombie.cs:649) and idles 2 s before it picks a target (MushroomZombie.cs:590-596), so it gets its
    /// <c>initialWakeUpTime</c> (MushroomZombie.cs:38) plus that idle. A vine gets the time to grow
    /// <see cref="MinGrowth"/> at its <c>growingSpeed</c>.
    /// A raven only steals the voice of a victim the gloom assigns, so the step assigns the player and starts the theft
    /// as <c>GloomVoiceConfuser</c> does (GloomVoiceConfuser.cs:147, 345-348) and checks the theft took.
    /// </summary>
    IEnumerator MobBehaviour(MobEntry entry, GameObject go)
    {
        var c = Character.localCharacter;
        var body = go.GetComponentInChildren<Character>();
        Vector3 Where() => body != null ? body.Center : go.transform.position;
        var scout = go.GetComponentInChildren<Scoutmaster>();
        var swarm = go.GetComponentInChildren<BeeSwarm>();
        var bubble =
            entry.Name == "AntiSphere_Projectile" ? go.GetComponentInChildren<AntiSphere>() : null;
        var bubbleItems =
            bubble != null ? GameMember.Field<AntiSphere, List<Item>>("ACTIVE_ITEMS") : null;
        Item lifted = null;
        if (
            bubble != null
            && SandboxActions.SpawnItemAt(
                FindItem(SandboxActions.Items, AppleFragment),
                bubble.transform.position
            )
        )
            lifted = SandboxActions.LastSpawned.GetComponent<Item>();
        float liftedFrom = lifted != null ? lifted.transform.position.y : 0f;
        bool taken = false;
        float rose = 0f;
        string staged = StageMob(scout, swarm, c);
        if (stepSkip != null)
            yield break;
        var start = Where();
        float size = BoundsSize(go);
        float near = Vector3.Distance(start, c.Center);
        // Read now: a mob destroyed in its first frames is still classified.
        bool selfRemoves =
            entry.Name.Contains("Explosion", System.StringComparison.Ordinal)
            || (
                go != null
                && (
                    go.GetComponentInChildren<RemoveAfterSeconds>(true) != null
                    || go.GetComponentInChildren<DestroyAfterTime>(true) != null
                )
            );
        // Not waited for: sampling below starts this frame.
        if (go != null)
            EnqueueShot("spawned");
        int ropesInWorld = FindObjectsByType<Rope>(FindObjectsSortMode.None).Length;
        bool family = false;
        foreach (var f in SpawnFamilies)
            family |= entry.Name.Contains(f, System.StringComparison.Ordinal);
        spawnFamily = SpawnFamily.None;
        spawnSetupNote = null;
        float setupWatch = 0f;
        if (family && go != null)
        {
            setupWatch = SpawnSetup(entry, go);
            if (!stepOk || stepSkip != null)
                yield break;
        }
        float moved = 0f;
        float closest = near;
        float grew = 0f;
        bool targeted = false;
        bool blinded = false;
        bool grabbed = false;
        var grabbedRef =
            scout != null ? GameMember.Field<CharacterData, Character>("grabbedPlayer") : null;
        var zombie = go.GetComponentInChildren<MushroomZombie>();
        var raven = go.GetComponentInChildren<VoiceThief>();
        int actor = c.photonView.Owner.ActorNumber;
        bool stole = false;
        if (raven != null)
        {
            raven.AssignVictim(actor, 10f);
            // SetActivelyStealing overrides the victim's voice transform (VoiceThief.cs:182).
            if (c.GetComponentInChildren<CharacterVoiceTransformProvider>() != null)
                raven.SetActivelyStealing(true);
        }
        // A vine's length is its own state, the origin's y scale (MagicBeanVine.cs:42). Its renderer bounds are not:
        // read at spawn they still held the prefab's full-length pose (vr24 frame), so a growing vine measured
        // "grew 0.00 m" (vr25) while its frame showed it grown.
        var vine = go.GetComponentInChildren<MagicBeanVine>();
        var vineOrigin = vine != null ? vine.vineOriginTransform : null;
        bool grows = vineOrigin != null || go.GetComponentInChildren<AOE>(true) != null;
        float vineStart = vineOrigin != null ? vineOrigin.localScale.y : 0f;
        // BLIND (explosions, flash plants): in VR the view must never wash out (comfort.events, vr.34).
        var wash = PeakXR.VR.VRSession.Active ? BlindWashRenderer() : null;
        bool washed = false;
        float window =
            zombie != null ? GameTiming.Budget(GameTiming.ZombieWakeSeconds(zombie))
            : vineOrigin != null ? GameTiming.Budget(GameTiming.VineGrowSeconds(vine, MinGrowth))
            : staged != null ? StagedWatch
            : 3f;
        window = Mathf.Max(window, setupWatch);
        float end = Now + window;
        // The wake waits on the player's look (MushroomZombie.cs:517), so the rise is timed from the wake itself.
        float wokeAfter = -1f;
        float spawnedAt = Now;
        while (
            Now < end
            && go != null
            && !(zombie != null && targeted)
            && !(vineOrigin != null && grew > MinGrowth)
            && !(staged != null && Came(scout, swarm, near - closest, targeted, grabbed, moved))
        )
        {
            var p = Where();
            moved = Mathf.Max(moved, Vector3.Distance(p, start));
            closest = Mathf.Min(closest, Vector3.Distance(p, c.Center));
            grew = Mathf.Max(
                grew,
                vineOrigin != null ? vineOrigin.localScale.y - vineStart : BoundsSize(go) - size
            );
            targeted |=
                (scout != null && scout.currentTarget == c)
                || (swarm != null && swarm.currentAggroCharacter == c)
                || (zombie != null && zombie._currentTarget == c);
            grabbed |= body != null && grabbedRef != null && grabbedRef(body.data) == c;
            blinded |= c.data.isBlind;
            if (lifted != null)
            {
                taken |= bubbleItems(bubble).Contains(lifted);
                rose = Mathf.Max(rose, lifted.transform.position.y - liftedFrom);
            }
            stole |=
                raven != null
                && raven.CurrentlyStealing
                && VoiceThief.Assignments.TryGetValue(actor, out var thief)
                && thief == raven;
            if (wash != null && c.data.isBlind)
                washed |= BlindWashedOut(wash);
            if (
                zombie != null
                && wokeAfter < 0f
                && zombie.currentState != MushroomZombie.State.Sleeping
            )
            {
                wokeAfter = Now - spawnedAt;
                end = Mathf.Max(end, Now + GameTiming.Budget(GameTiming.ZombieRiseSeconds(zombie)));
                window = end - spawnedAt;
            }
            yield return null;
        }
        string check = family ? SpawnAssert(go) : null;
        bool gone = go == null;
        if (!gone)
            yield return Shot("05-mob-" + entry.Name);
        var note =
            $"moved {moved:0.00} m, closest {closest:0.0} m (from {near:0.0}), targeted {targeted}, "
            + $"blinded the player {blinded}, grew {grew:0.00} m, gone {gone}, watched {window:0.0} s"
            + (
                vine != null
                    ? $", vine {vineStart:0.00} m at the start, growingSpeed {vine.growingSpeed:0.0} m/s"
                    : ""
            )
            + (zombie != null ? $", zombie {zombie.currentState}, {ZombieWoke(wokeAfter)}" : "")
            + (raven != null ? $", stealing the player's voice {stole}" : "")
            + (staged != null ? $", {staged}" : "")
            + (scout != null ? $", grabbed the player {grabbed}" : "")
            + (bubble != null ? F($", an Apple inside taken {taken}, rose {rose:0.00} m") : "")
            + (spawnSetupNote != null ? ", " + spawnSetupNote : "")
            + $", ropes in world: {ropesInWorld}";
        bool alive =
            bubble != null ? taken && rose > MinBubbleRise
            : staged != null ? Came(scout, swarm, near - closest, targeted, grabbed, moved)
            : moved > 0.3f
                || near - closest > 0.3f
                || targeted
                || blinded
                || (grows && grew > MinGrowth)
                || (gone && selfRemoves)
                || stole;
        if (washed)
            Fail("BLIND washed out the view: " + note);
        else if (family && check == null)
            stepSkip = "spawn only: no behaviour judged; " + note;
        else if (family && check.StartsWith("fail: ", System.StringComparison.Ordinal))
            Fail("spawn check: " + check.Substring(6) + "; " + note);
        else if (family)
            stepNote = "spawn check: " + check.Substring(4) + "; " + note;
        else if (gone && !selfRemoves)
            Fail("removed itself, and nothing in it removes itself by design: " + note);
        else if (!alive)
            Fail("no sign of behaviour: " + note);
        else
            stepNote = note;
    }

    /// <summary>
    /// The setup a spawn-check family needs before it can be judged; returns the least watch (s). An anchor with its
    /// rope spawns that rope only in <c>OnJoinedRoom</c> (RopeAnchorWithRope.cs:21-24), which never fires for a mob
    /// spawned mid-room, so the step calls <c>SpawnRope</c> (:27-37) as the game does on joining; the rope goes with
    /// the anchor at despawn. A free rope gets <see cref="FreeRopeSegments"/>. A flag keeps its spawn spot. Only a
    /// spawn that is ours (offline, PhotonNetwork.Instantiate, SandboxActions.cs:432) is set up: otherwise its family
    /// has no check.
    /// </summary>
    float SpawnSetup(MobEntry entry, GameObject go)
    {
        var anchor = go.GetComponentInChildren<RopeAnchorWithRope>();
        if (anchor != null)
        {
            if (anchor.rope != null || !anchor.photonView.IsMine)
                return 0f;
            Rope rope;
            try
            {
                rope = anchor.SpawnRope();
            }
            catch (System.Exception e) when (e is not System.OutOfMemoryException)
            {
                SetupFailed("SpawnRope threw: " + e.Message);
                return 0f;
            }
            if (rope == null)
            {
                SetupFailed("SpawnRope returned no rope");
                return 0f;
            }
            spawned.Add(anchor.ropeInstance);
            spawnFamily = SpawnFamily.AnchorRope;
            spawnAnchor = anchor;
            spawnSetupNote = "rope spawned by the step (OnJoinedRoom does not fire mid-room)";
            return anchor.spoolOutTime + 1f;
        }
        var free = go.GetComponentInChildren<Rope>();
        if (free != null)
        {
            if (free.attachmenState != Rope.ATTACHMENT.unattached || !free.photonView.IsMine)
                return 0f;
            free.Segments = FreeRopeSegments;
            spawnFamily = SpawnFamily.FreeRope;
            spawnRope = free;
            spawnMeanY = MeanSegmentY(free);
            spawnSetupNote = "length 10 set by the step as SpawnRope does";
            return 2f;
        }
        if (
            go.GetComponentInChildren<RopeAnchor>() != null
            || entry.Name.Contains("Preview", System.StringComparison.Ordinal)
        )
            return 0f;
        if (entry.Name.StartsWith("Flag_", System.StringComparison.Ordinal))
        {
            spawnFamily = SpawnFamily.Flag;
            spawnPos = go.transform.position;
            return 0f;
        }
        if (entry.Name.Contains("_Placed", System.StringComparison.Ordinal))
            spawnFamily = SpawnFamily.Placed;
        return 0f;
    }

    /// <summary>
    /// The spawn-check family's verdict at the end of the watch: <c>"ok: detail"</c>, <c>"fail: detail"</c>, or null
    /// when the family has nothing to check. Reads state only.
    /// </summary>
    string SpawnAssert(GameObject go)
    {
        if (go == null)
            return "fail: removed itself";
        switch (spawnFamily)
        {
            case SpawnFamily.AnchorRope:
                return AnchorRopeCheck();
            case SpawnFamily.FreeRope:
                return FreeRopeCheck();
            case SpawnFamily.Flag:
                return FlagCheck(go);
            case SpawnFamily.Placed:
                return PlacedCheck(go);
            default:
                return null;
        }
    }

    /// <summary>
    /// The anchor's rope is anchored (AttachToAnchor_Rpc, Rope.cs:269), spooled out to its length
    /// (RopeAnchorWithRope.cs:38-46; Rope.cs:139-141 adds a segment per Update), and starts at the anchor point:
    /// segment 0 is the rope's root, which SpawnRope puts at <c>anchorPoint</c> (RopeAnchorWithRope.cs:32), and
    /// AddSegment (Rope.cs:315-351) places the first segment there on a world-anchored joint. That is not a Tie result:
    /// offline, AttachToAnchor_Rpc runs while the rope has no segment, so its <c>ropeSegments.Count &gt; 0</c> guard
    /// skips Tie (Rope.cs:281). An antigrav rope must rise: its highest segment 1 m over the root (Rope.cs:159-165);
    /// a normal one lies on the ground, as the anchor spawns 0.5 m up (SandboxActions.cs:395), so its hang is not judged.
    /// </summary>
    string AnchorRopeCheck()
    {
        var rope = spawnAnchor != null ? spawnAnchor.rope : null;
        if (rope == null)
            return "fail: the anchor holds no rope";
        var segs = rope.GetRopeSegments();
        int need = Mathf.FloorToInt(spawnAnchor.ropeSegmentLength) - 1;
        var point = spawnAnchor.anchor != null ? spawnAnchor.anchor.anchorPoint : null;
        float gap =
            segs.Count > 0 && segs[0] != null && point != null
                ? Vector3.Distance(segs[0].position, point.position)
                : float.PositiveInfinity;
        float rise = Rise(segs);
        var detail = F(
            $"rope {rope.attachmenState}, {segs.Count} segments (want {need}), root gap {gap:0.00} m, highest segment {rise:+0.00;-0.00} m over the root{(rope.antigrav ? ", antigrav" : "")}"
        );
        bool ok =
            rope.attachmenState == Rope.ATTACHMENT.anchored
            && segs.Count >= need
            && gap <= 0.5f
            && (!rope.antigrav || rise >= MinAntigravRise);
        return (ok ? "ok: " : "fail: ") + detail;
    }

    string FreeRopeCheck()
    {
        if (spawnRope == null)
            return "fail: the rope is gone";
        var segs = spawnRope.GetRopeSegments();
        float risen = MeanSegmentY(spawnRope) - spawnMeanY;
        var detail = F(
            $"{segs.Count} segments (want {FreeRopeSegments}), mean height {risen:+0.00;-0.00} m since the setup{(spawnRope.antigrav ? ", antigrav" : "")}"
        );
        bool ok = segs.Count >= FreeRopeSegments && (!spawnRope.antigrav || risen >= 0.3f);
        return (ok ? "ok: " : "fail: ") + detail;
    }

    // segs[^1] is the root's neighbour (AddSegment, Rope.cs:313-361), not the free end, so judge the highest segment.
    static float Rise(List<Transform> segs)
    {
        if (segs.Count < 2 || segs[0] == null)
            return 0f;
        float top = float.NegativeInfinity;
        for (int i = 1; i < segs.Count; i++)
            if (segs[i] != null)
                top = Mathf.Max(top, segs[i].position.y);
        return float.IsNegativeInfinity(top) ? 0f : top - segs[0].position.y;
    }

    static float MeanSegmentY(Rope rope)
    {
        var segs = rope.GetRopeSegments();
        float sum = 0f;
        int n = 0;
        foreach (var t in segs)
        {
            if (t == null)
                continue;
            sum += t.position.y;
            n++;
        }
        return n > 0 ? sum / n : rope.transform.position.y;
    }

    /// <summary>A flag stands within 20 degrees of upright, has neither sunk into terrain nor been thrown above where
    /// the harness put it (ground + 0.5 m, SandboxActions.cs:395), and drifted less than 1 m. Only meshes count: the
    /// checkpoint flag's smoke reached 1.04 m under the ground in the 2026-11-13 run. A checkpoint flag is judged sunk
    /// on its cloth (CheckpointFlag.flagRenderer, decomp CheckpointFlag.cs:21), since its pole may be buried.</summary>
    string FlagCheck(GameObject go)
    {
        Renderer lowestPart = null;
        var b = new Bounds(go.transform.position, Vector3.zero);
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r is not (MeshRenderer or SkinnedMeshRenderer))
                continue;
            var rb = r.bounds;
            if (lowestPart == null)
            {
                b = rb;
                lowestPart = r;
                continue;
            }
            if (rb.min.y < b.min.y)
                lowestPart = r;
            b.Encapsulate(rb);
        }
        if (lowestPart == null)
            return "fail: no mesh renderer on the flag";
        var flag = go.GetComponentInChildren<CheckpointFlag>();
        bool cloth = flag != null && flag.flagRenderer != null && flag.flagRenderer.enabled;
        float sunk = cloth ? flag.flagRenderer.bounds.min.y : b.min.y;
        float angle = Vector3.Angle(go.transform.up, Vector3.up);
        var drift = go.transform.position - spawnPos;
        drift.y = 0f;
        bool ground = Terrain(b.center, Vector3.down, 50f, out var hit);
        float overSpawn = b.min.y - spawnPos.y;
        bool ok =
            angle <= 20f
            && (!ground || sunk >= hit.point.y - 0.3f)
            && overSpawn <= 0.3f
            && drift.magnitude < 1f;
        var detail =
            F($"tilted {angle:0} deg, {(cloth ? "cloth bottom" : "lowest point")} ")
            + (ground ? F($"{sunk - hit.point.y:+0.00;-0.00} m over terrain") : "no terrain below")
            + F($", {overSpawn:+0.00;-0.00} m over the spawn, drifted {drift.magnitude:0.00} m")
            + (
                ground
                    ? F($", lowest part {lowestPart.name} {b.min.y - hit.point.y:+0.00;-0.00} m")
                    : $", lowest part {lowestPart.name}"
            )
            + (flag != null ? $", flag renderer {(cloth ? "on" : "off")}" : "");
        return (ok ? "ok: " : "fail: ") + detail;
    }

    /// <summary>A placed prop is something to use: an enabled IInteractible on it (ScoutCannonFuse.cs:3). None at all
    /// (the stove may have no script of its own) is no check.</summary>
    static string PlacedCheck(GameObject go)
    {
        string disabled = null;
        foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (mb is not IInteractible)
                continue;
            if (mb.isActiveAndEnabled)
                return "ok: interactable " + mb.GetType().Name;
            disabled ??= mb.GetType().Name;
        }
        return disabled != null ? $"fail: no enabled interactable ({disabled} is off)" : null;
    }

    /// <summary>Seconds a staged Scoutmaster or swarm gets to come for the player: a ragdoll spawned 0.5 m up
    /// stands first, then walks (or flies) in.</summary>
    const float StagedWatch = 6f;

    /// <summary>Seconds a called Scoutmaster chases whoever called him (Action_CallScoutmaster.forcedChaseTime).</summary>
    const float ScoutCallSeconds = 10f;

    /// <summary>
    /// The context the Scoutmaster and a bee swarm act in, or null for other mobs. Solo, the Scoutmaster never picks a
    /// target (LookForTarget and VerifyTarget want two viable players, Scoutmaster.cs:329, :683), so he is called to
    /// the player as <c>Action_CallScoutmaster</c> calls him (Action_CallScoutmaster.cs:9: <c>SetCurrentTarget</c> with a
    /// forced time, whose RPC this sends, Scoutmaster.cs:120-147); a forced target chases (Chase, :505-545). A swarm
    /// aggroes only a player within <c>defaultAggroDistance</c> (UpdateAggro, BeeSwarm.cs:251-273), and the 6 m spawn
    /// left it idling back to its spawn point, so it is moved in to half that range, as a player walks up to bees.
    /// It flies straight at its target with a solid collider (BeeSwarm.cs:164), so the spot needs a clear flight to the
    /// player: sweeping out from the player catches a spot behind a collider and one inside it. Skips the step, with
    /// the reason, when no heading has one.
    /// </summary>
    string StageMob(Scoutmaster scout, BeeSwarm swarm, Character c)
    {
        if (scout != null)
        {
            scout
                .GetComponent<PhotonView>()
                .RPC("RPCA_SetCurrentTarget", RpcTarget.All, c.photonView.ViewID, ScoutCallSeconds);
            return F(
                $"called to the player for {ScoutCallSeconds:0} s (ascent {Ascents.currentAscent})"
            );
        }
        if (swarm == null)
            return null;
        float range = swarm.defaultAggroDistance;
        float off = range * 0.5f;
        var away = swarm.transform.position - c.Center;
        away.y = 0f;
        var forward = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.forward;
        float radius = swarm.GetComponentInChildren<SphereCollider>().radius;
        int mask = 0;
        for (int l = 0; l < 32; l++)
        {
            if (!Physics.GetIgnoreLayerCollision(swarm.gameObject.layer, l))
                mask |= 1 << l;
        }
        string refused = "";
        for (int i = 0; i < ApproachHeadings; i++)
        {
            float yaw = ApproachYaw(i);
            var dir = Quaternion.Euler(0f, yaw, 0f) * forward;
            if (
                Physics.SphereCast(
                    c.Center,
                    radius,
                    dir,
                    out var hit,
                    off,
                    mask,
                    QueryTriggerInteraction.Ignore
                )
            )
            {
                refused += F(
                    $", {yaw:0} deg refused by {hit.collider.name} at {hit.distance:0.0} m"
                );
                continue;
            }
            var at = c.Center + dir * off;
            swarm.transform.position = at;
            if (swarm.TryGetComponent(out Rigidbody rb))
            {
                rb.position = at;
                rb.linearVelocity = Vector3.zero;
            }
            return F(
                $"moved to {off:0.0} m, inside its {range:0.0} m aggro range, {yaw:0} deg off the look{refused}"
            );
        }
        SetupSkip(
            F($"no clear {off:0.0} m flight to the player in {ApproachHeadings} headings{refused}")
        );
        return stepSkip;
    }

    /// <summary>A staged mob came for the player: the Scoutmaster 0.3 m closer or holding the player; the swarm
    /// aggroed on the player and 0.3 m closer.</summary>
    /// <summary>Movement (m) that, with the player targeted, shows the Scoutmaster acting even without coming
    /// closer: run 71's moved 51.8 m targeting the player and stayed 10.9 m off.</summary>
    const float ScoutRoams = 5f;

    static bool Came(
        Scoutmaster scout,
        BeeSwarm swarm,
        float closer,
        bool targeted,
        bool grabbed,
        float moved
    ) =>
        scout != null
            ? closer > 0.3f || grabbed || (targeted && moved > ScoutRoams)
            : swarm != null && targeted && closer > 0.3f;

    static string ZombieWoke(float after) =>
        after < 0f ? "never woke" : F($"woke after {after:0.0} s");

    /// <summary>Growth (m) that counts as a sign of life.</summary>
    const float MinGrowth = 0.2f;

    /// <summary>How far (m) an item in a bubble must rise: it accelerates at 0.2 g (AntiSphere.cs:147), metres in the
    /// 3 s watch, where a resting Apple does not move.</summary>
    const float MinBubbleRise = 0.2f;

    // Antigrav anchor ropes only: above every root-neighbour height seen (antigrav at most +0.44 m, the hanging Helicopter rope's swing +0.64 m),
    // and a tenth of a straight rise (29-39 segments at about 0.4 m spacing, Rope.cs:21/:359 and the logged neighbours, stand about 10 m up).
    const float MinAntigravRise = 1f;

    static float BoundsSize(GameObject go)
    {
        if (go == null)
            return 0f;
        bool any = false;
        var b = new Bounds();
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled)
                continue;
            if (any)
                b.Encapsulate(r.bounds);
            else
                b = r.bounds;
            any = true;
        }
        return any ? b.size.magnitude : 0f;
    }

    /// <summary>
    /// After a segment jump: the body stands on ground (a terrain or map hit within 2.5 m under the torso) and is
    /// grounded once it has had the time to fall to the ground found under it (at least 4 s), and the view sits at
    /// the avatar's head (within 0.8 m) and outside terrain. A view detached from the body (passed out, or a tumble with
    /// Camera.DetachOnRagdoll on) is away from the head by design, so only the terrain check applies.
    /// </summary>
    IEnumerator Landing()
    {
        var c = Character.localCharacter;
        var rig = PeakXR.VR.VRRig.Instance;
        if (c == null)
        {
            Fail("no local character after the jump");
            yield break;
        }
        float drop = GroundBelow(c.Center, 1000f);
        float wait = Mathf.Max(4f, GameTiming.Budget(GameTiming.FallSeconds(drop)));
        float start = Now;
        yield return WaitFor(() => c.data.isGrounded, wait);
        // Judged once the body has come to rest, not on a touch-down mid slide or tumble (run 61: grounded for a
        // frame while falling 11 m/s, the view still in the fall view), and has stayed at rest a moment: run 10's
        // vr.86 read the touch-down frame of the 0.9 m drop PeakGround's warp then left under the feet, before #246
        // (moving -0.7 m/s, the head bone 0.9 m off the eye; every settled landing reads 0.45-0.5 m). At rest also means
        // up again: the view stays in the own eyes through a tumble, at standing height over a head that lies down, and
        // control takes about 1.4 s to pass 0.9 after the fall (Character.cs:1130-1144).
        float restSince = float.PositiveInfinity;
        yield return WaitFor(
            () =>
            {
                if (
                    !c.data.isGrounded
                    || Mathf.Abs(c.data.avarageVelocity.y) >= 1f
                    || c.data.fallSeconds > 0f
                    || c.data.currentRagdollControll <= 0.9f
                )
                    restSince = float.PositiveInfinity;
                else if (float.IsPositiveInfinity(restSince))
                    restSince = Now;
                return Now - restSince >= LandingRestSeconds;
            },
            4f + LandingRestSeconds
        );
        float waited = Now - start;
        float ground = GroundBelow(c.Center, 200f);
        string view = "flat view";
        float eyeGap = 0f;
        bool buried = false;
        bool detached = false;
        if (PeakXR.VR.VRSession.Active && rig != null && rig.Head != null)
        {
            var eye = rig.Head.position;
            eyeGap = Vector3.Distance(eye, c.Head);
            detached = !PeakXR.Rig.RigDriver.ViewOnBody;
            // Inside rock and not hidden behind black (rig.camera's eye guard).
            buried = PeakXR.Rig.RigDriver.EyeInside(eye) && PeakXR.VR.VRFade.Target < 0.99f;
            view =
                $"eye {eyeGap:0.00} m from the head{(detached ? " (view detached)" : "")}{(buried ? ", inside terrain" : "")}";
        }
        // Height, fall speed and time in the air tell a spawn in open air from a body stuck in a pose.
        var note =
            $"{view}, torso at {c.Center.y:0.0} m moving {c.data.avarageVelocity.y:0.0} m/s up, {c.data.sinceGrounded:0.0} s off the ground, ground {(ground < 0f ? "none within 200 m" : ground.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m")} under the torso, grounded {c.data.isGrounded} after {waited:0.0} of {wait:0.0} s (fall {(drop < 0f ? "unknown" : drop.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m")})";
        if (ground < 0f || ground > 2.5f)
            Fail("no ground under the player: " + note);
        else if (!c.data.isGrounded)
            Fail($"not grounded {wait:0.0} s after the jump: " + note);
        else if (eyeGap > 0.8f && !detached)
            Fail("view far from the head: " + note);
        else if (buried)
            Fail("view inside terrain: " + note);
        Note(note);
    }

    /// <summary>How long (s) a landed body stays grounded and still before <see cref="Landing"/> judges it.</summary>
    const float LandingRestSeconds = 0.5f;

    /// <summary>Distance from <paramref name="from"/> down to terrain or map geometry; -1 when none within
    /// <paramref name="range"/>.</summary>
    static float GroundBelow(Vector3 from, float range) =>
        Terrain(from, Vector3.down, range, out var hit) ? hit.distance : -1f;

    /// <summary>
    /// The game's Peak warp target, <c>MapHandler.respawnThePeak</c> (MapHandler.cs:101, used only by the debug
    /// <c>JumpToSegmentLogic</c>, :1074), sat over no ground in vr24 and vr25: (0.3, 826.8, 1699.0), behind TheKiln's
    /// camp (z 1979), where the body fell for 10 s through 430 m of void. The game itself counts the Peak from its
    /// last progress point on (<c>IsAtPeak</c>: z past <c>progressPoints.Last()</c>, MountainProgressHandler.cs:198-205),
    /// so when the warp target has no ground within a short drop, this stands the player on the ground under that
    /// point.
    /// </summary>
    static readonly float[] PeakGroundRings = { 0f, 3f, 6f };

    IEnumerator PeakGround()
    {
        var c = Character.localCharacter;
        var map = Singleton<MapHandler>.Instance;
        if (c == null || map == null || map.respawnThePeak == null)
            yield break;
        var respawn = map.respawnThePeak.position;
        // A spawn drops the body a few metres at most (base camp spawns sit 6-7 m up, CharacterSpawner.cs:65).
        if (GroundBelow(respawn, 20f) >= 0f)
            yield break;
        var progress = Singleton<MountainProgressHandler>.Instance;
        var points = progress != null ? progress.progressPoints : null;
        Transform peak = null;
        if (points != null)
        {
            foreach (var p in points)
            {
                if (p != null && p.transform != null && p.biome == Biome.BiomeType.Peak)
                    peak = p.transform;
            }
        }
        if (peak == null)
        {
            Fail(
                $"respawnThePeak {respawn} has no ground under it and no Peak progress point is listed"
            );
            yield break;
        }
        // Real ground near the point, level enough to stand on (PEAK 3.0.1's first hit under it, VolcanoModel, let the
        // body fall at 11 m/s, run 61), probed at the point and in rings 3 and 6 m around it.
        RaycastHit hit = default;
        bool found = false;
        foreach (float r in PeakGroundRings)
        {
            for (int i = 0; i < (r > 0f ? 8 : 1) && !found; i++)
            {
                var at = peak.position + Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * r;
                found =
                    Terrain(at + Vector3.up * 200f, Vector3.down, 1000f, out hit)
                    && Vector3.Angle(hit.normal, Vector3.up) <= 30f;
            }
            if (found)
                break;
        }
        if (!found)
        {
            Fail(
                $"respawnThePeak {respawn} has no ground under it, nor has the Peak progress point {peak.position}"
            );
            yield break;
        }
        // The warp moves the centre, which stands about 1 m over the feet: 0.5 m over the ground put the feet into
        // the Splitmesh, where the body stood on a lower surface with its hips 0.35 m under the ground and popped
        // out 3 s later, after vr.86's landing had run out (#246).
        SandboxActions.Warp(c, CentreOver(c, hit.point + Vector3.up * 0.1f));
        yield return Wait(0.5f);
        yield return WaitFor(() => !c.warping, 3f);
        Note(
            $"respawnThePeak {respawn} has no ground under it; stood on {hit.collider.name} at {hit.point}, {Vector3.Angle(hit.normal, Vector3.up):0} deg from level, by the Peak progress point {peak.position}"
        );
    }
}
