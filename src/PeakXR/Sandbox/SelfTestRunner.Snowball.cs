using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>Snowball steps (#211): a ball the body walks into on Alpine snow rolls and grows, and one too big to
/// lift stays on the ground with no PeakXR cue.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How far (m) out from the player <see cref="SnowRollStep"/> looks for snow on a 2 m grid first.</summary>
    const float SnowSearch = 30f;

    /// <summary>How far (m) it then looks on a 5 m grid: the one Alpine run that reached the step found no level snow
    /// within 30 m of the segment's start (#211).</summary>
    const float SnowSearchWide = 150f;

    /// <summary>The segment loop's Alpine segment sat on another biome (Mesa): the snow steps wait for
    /// <see cref="SnowTrip"/>.</summary>
    bool snowPending;

    /// <summary>How many snow spots <see cref="SnowRollStep"/> tries for one where the ball comes to rest.</summary>
    const int SnowSpotTries = 3;

    /// <summary>How far (m) a new spot must lie from one where the ball rolled on: the same slab or slope.</summary>
    const float SnowSpotGap = 10f;

    /// <summary>Least the ball must roll (m) on the walk for the body to count as rolling it.</summary>
    const float SnowMinRoll = 0.5f;

    /// <summary>How far (m) from the resting ball the body stands before it walks into it: the walk-in that rolled the
    /// ball 1.99, 1.50 and 1.91 m in 3 of 3 runs (#211, b23).</summary>
    const float SnowWalkFrom = 1.2f;

    /// <summary>Most the ground under the walk-up's stand may sit over or under the ball's (m), as for a level spot
    /// beside a case: from a stand 1.0-1.35 m up a rise the body slid 0.7-1.0 m down into the ball while the warp
    /// settled, and the step skipped (#319, b58).</summary>
    const float SnowStandRise = 0.25f;

    /// <summary>Half the side (m) of the step's own snow pad (<see cref="SnowPad"/>), the ball on its middle: the body
    /// stands <see cref="SnowWalkFrom"/> off and walks 3.4-3.5 m (b60), so it ends 2.3 m past the middle, on any
    /// heading.</summary>
    const float SnowPadHalf = 4f;

    /// <summary>The own pad's name in the notes.</summary>
    const string OwnSnow = "the step's own snow pad";

    /// <summary>Run in the segment loop at the Alpine segment, where the snow is. When that segment is not on the
    /// Alpine biome (<c>MapHandler.GetCurrentBiome</c>, MapHandler.cs:1147: today's map put Mesa there) the steps wait
    /// for <see cref="SnowTrip"/> at the end of the run, unless <paramref name="last"/>: then they run here and skip
    /// with the biome.</summary>
    IEnumerator SnowSteps(bool last = false)
    {
        var map = Singleton<MapHandler>.Instance;
        // A flat run lists none of them (VRStepRuns): it keeps its skips here, with no level load.
        if (!last && VRRun && map != null && map.GetCurrentBiome() != Biome.BiomeType.Alpine)
        {
            snowPending = true;
            Plugin.Log.LogInfo(
                $"[selftest] snow steps: this map's Alpine segment is {map.GetCurrentBiome()}; they run on an Alpine level at the end"
            );
            yield break;
        }
        // Restoring: the step may lay its own snow pad, which must go after it.
        yield return Restoring("vr.580-snowball-roll", 60f, SnowRollStep());
        yield return WaitFor(() => !Character.localCharacter.warping, 3f);
        yield return HandStep(
            "vr.580b-grip-ring-shots-snow",
            60f,
            GripRingShotsStep("vr.580b-grip-ring-shots-snow", "snow")
        );
        yield return VRStep("vr.580c-menu-panels-snow", 45f, MenuPanelsSnowCheck());
        yield return WarpBack();
    }

    /// <summary>The snow steps' ids: a filtered run that selects one loads the Alpine level for it (Needs).</summary>
    static readonly string[] SnowTripIds = { "08-alpine-level", "08-alpine-Alpine" };

    /// <summary>
    /// The snow steps (#211) when today's map had no Alpine biome (<see cref="snowPending"/>): a level whose biome ids
    /// have 'A' (<see cref="LevelWithBiome"/>) is loaded as the Mesa trip loads one (<see cref="BiomeLevel"/>), then
    /// the Alpine segment is jumped to and <see cref="SnowSteps"/> run there. The run ends on that level, so the old
    /// map is not needed back; the level offset is restored, and the old map's settle spots dropped. With no such
    /// level, or a load that failed, the steps still run and skip with the biome.
    /// </summary>
    IEnumerator SnowTrip()
    {
        if (!snowPending)
            yield break;
        snowPending = false;
        // A filtered run that names none of them loads nothing and leaves the map as it is.
        if (Filtered("08-alpine-level"))
            yield break;
        int level = LevelWithBiome('A', out string where);
        if (level >= 0)
        {
            where = "Alpine " + where;
            int offset = NextLevelService.debugLevelIndexOffset;
            yield return Run("08-alpine-level", 480f, BiomeLevel(level, "08-alpine-level", where));
            NextLevelService.debugLevelIndexOffset = offset;
            var map = Singleton<MapHandler>.Instance;
            if (Ready && map != null)
            {
                settleHome.Clear();
                if (VRSession.Active && VRRig.Instance != null && VRRig.Instance.Head != null)
                    levelFacing = Flat(VRRig.Instance.Head.forward);
                SandboxActions.SetGodMode(true);
                if (map.GetCurrentSegment() != Segment.Alpine)
                    yield return Run(
                        "08-alpine-Alpine",
                        120f,
                        Jump(Segment.Alpine, "08-alpine-Alpine")
                    );
            }
        }
        else
            Plugin.Log.LogInfo(
                "[selftest] snow steps: no other level has the Alpine biome (MapBaker.BiomeIDs)"
            );
        yield return SnowSteps(last: true);
    }

    /// <summary>
    /// vr.580: the body walks into a small snowball resting on snow, as a flat player rolls one. The game turns its
    /// hand colliders off (<c>RigCreatorCollider.disableOnStart</c>, RigCreatorCollider.cs:22-27), so a VR hand cannot
    /// shove the ball, and no hand shove is added (owner decision, #211). The ball grows only on a
    /// snowy contact while it rolls faster than <c>minimumSpeedToGrow</c> (Snowball.cs:115, :278-306), and snow is
    /// a Terrain-layer or Stone1-tagged renderer whose material name has "snow" or "ice" (Snowball.cs:308-325). The
    /// Alpine segment can sit on a Mesa biome (<c>MapHandler.GetCurrentBiome</c>, MapHandler.cs:1147), which has no
    /// snow: that is a SKIP naming the biome. When none of the map's nearest spots takes the ball, the step lays its own
    /// level one (<see cref="SnowPad"/>): the roll, the touch and the growth are judged the same there (#319).
    /// </summary>
    IEnumerator SnowRollStep()
    {
        var map = Singleton<MapHandler>.Instance;
        Biome.BiomeType? biome = map != null ? map.GetCurrentBiome() : null;
        if (biome != Biome.BiomeType.Alpine)
        {
            SetupSkip($"biome is {biome?.ToString() ?? "unknown"}: needs an Alpine-biome map");
            yield break;
        }
        var c = Character.localCharacter;
        // Ice counts as snow to the game (Snowball.cs:311-318), so an icy rock slab passes the snow test, but a ball
        // rolls on there and the game's braking restarts while it moves at minimumSpeedToGrow (Snowball.cs:183-198):
        // a spot where the ball does not come to rest is dropped and the next nearest one tried.
        var tried = new List<Vector3>();
        string rolled = "";
        Item ball = null;
        ItemScaleSyncer scaler = null;
        string on = "";
        var feet = default(RaycastHit);
        bool own = false;
        while (ball == null && !own)
        {
            // Real snow first: every spot that rolled the ball on so far was an icy rock slab (#211).
            RaycastHit snow = default;
            own =
                tried.Count >= SnowSpotTries
                || (
                    !SnowGround(c.Center, SnowSearch, 2f, out snow, tried, iceOk: false)
                    && !SnowGround(c.Center, SnowSearchWide, 5f, out snow, tried, iceOk: false)
                    && !SnowGround(c.Center, SnowSearch, 2f, out snow, tried)
                    && !SnowGround(c.Center, SnowSearchWide, 5f, out snow, tried)
                );
            // The map's spots did not take the ball (b60: 2 of 6 alone and the full run, a slope that rolled it on at
            // 0.10-0.12 m/s or a stand 0.43 m up a rise): the last try is the step's own.
            var spot = snow.point;
            if (own)
            {
                // However the step ends, the body is off the pad before it goes: it can stand high over a slope.
                var home = c.Center;
                OnRestore(() => SandboxActions.Warp(c, home));
                if (!SnowPad(home, out spot))
                    break;
            }
            else
                tried.Add(spot);
            on = own ? OwnSnow : F($"{snow.collider.name} ({SnowMaterial(snow.collider)})");
            // The player stays put until the ball rests: standing by the spot, the ball rolled into the feet on the icy
            // slab (#211).
            ball = SpawnTestItem("Snowball", spot + Vector3.up * PropDrop);
            if (ball == null)
                yield break;
            // SpawnTestItem holds it still; this ball must roll.
            ball.rig.isKinematic = false;
            scaler = ball.GetComponent<ItemScaleSyncer>();
            if (scaler == null)
            {
                Fail("could not set up: the Snowball has no ItemScaleSyncer");
                yield break;
            }
            // Past the 0.2 s start grace and the 1 s on-ground rule before a contact can grow it (Snowball.cs:162-200),
            // then up to 3 s more until it has stayed under 0.1 m/s for 0.3 s (one ball read 0.09 m/s, still slowing, at 1.5 s).
            yield return Wait(1.5f);
            float until = Time.time + 3f,
                still = Time.time;
            while (ball != null && Time.time < until && Time.time - still < 0.3f)
            {
                if (ball.rig.linearVelocity.magnitude > 0.1f)
                    still = Time.time;
                yield return null;
            }
            if (ball == null)
            {
                Fail("could not set up: the snowball vanished before the walk");
                yield break;
            }
            if (Time.time - still >= 0.3f)
            {
                // The walk-up's stand, on the side the player came from, as WarpFacing and WarpTo find its ground.
                var rest = ball.Center();
                var standAt = rest + Flat(c.Center - rest) * SnowWalkFrom;
                bool under = Terrain(rest, Vector3.down, 1f, out var ground);
                bool level =
                    under
                    && Terrain(standAt + Vector3.up * 3f, Vector3.down, 8f, out feet)
                    && Mathf.Abs(feet.point.y - ground.point.y) <= SnowStandRise
                    && feet.normal.y >= 0.96f
                    && StandingRoom(feet.point);
                string rise =
                    under && feet.collider != null
                        ? F($"{feet.point.y - ground.point.y:0.00} m")
                        : "no ground";
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.580 spot {tried.Count + (own ? 1 : 0)}: the ball rests at {rest} on {on}; the stand {SnowWalkFrom:0.0} m off rises {rise}, slope up {(feet.collider != null ? feet.normal.y : 0f):0.00}, level {level}"
                    )
                );
                if (level)
                    break;
                rolled += F(
                    $"{(rolled.Length > 0 ? "; " : "")}rests on {on}, its stand {SnowWalkFrom:0.0} m off rises {rise} (needs {SnowStandRise:0.00} m, level, with room)"
                );
            }
            else
                rolled += F(
                    $"{(rolled.Length > 0 ? "; " : "")}{ball.rig.linearVelocity.magnitude:0.00} m/s on {on}"
                );
            feet = default;
            DespawnOne(ball.gameObject);
            ball = null;
        }
        if (ball == null)
        {
            SetupSkip(
                F(
                    $"no snow or ice spot where a snowball rests with a level stand beside it: the {tried.Count} nearest within {SnowSearchWide:0} m and the step's own pad{(rolled.Length > 0 ? ": " + rolled : "")}{(on == OwnSnow ? "" : "; no clear ground for the pad")}"
                )
            );
            yield break;
        }
        // The body walks up to the resting ball, as a player comes to a snowball, and faces it. The turn comes before the
        // warp: it pivots about the eyes, 0.3 m ahead of the body, so a half turn on the stand swung the body 0.65 m
        // off it, to 1.82-1.84 m from the ball (b62). What is left to turn after the warp is small.
        var rested = ball.Center();
        yield return TurnRigAndSettle(
            Vector3.SignedAngle(
                Flat(VRRig.Instance.Head.forward),
                Flat(rested - feet.point),
                Vector3.up
            ),
            "snow walk-up"
        );
        yield return WarpTo(feet.point);
        yield return TurnToward(rested, "snow walk-up");
        if (ball == null || scaler == null)
        {
            Fail("could not set up: the snowball vanished before the walk");
            yield break;
        }
        float stand = FlatDistance(ball.Center(), c.Center);
        float speed0 = ball.rig.linearVelocity.magnitude;
        float slid = FlatDistance(c.Center, feet.point);
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.580 walk-up: the body settled {slid:0.00} m off its stand, {stand:0.00} m from the ball, which moves at {speed0:0.00} m/s"
            )
        );
        // A walk-up warp can knock the ball (#211 run s1: 0.70 m at 0.55 m off) or end out of the walk's reach.
        if (speed0 >= 0.1f || stand < 0.8f || stand > 1.8f)
        {
            SetupSkip(
                F(
                    $"after the walk-up the snowball moves at {speed0:0.00} m/s and the body stands {stand:0.00} m from it (needs under 0.1 m/s and 0.8-1.8 m), {slid:0.00} m off its stand; on {on}"
                )
            );
            yield break;
        }
        // Judged from here: a knock before the walk, or a collider not the local body's, cannot pass.
        var probe = ball.rig.gameObject.AddComponent<SnowProbe>();
        probe.Local = c;
        var start = ball.transform.position;
        float scale0 = scaler.currentScale;
        float walked = 0f;
        yield return Walk(c, OffLeft, 1.5f, d => walked = d);
        yield return Wait(0.6f);
        if (ball == null || scaler == null)
        {
            Fail("the snowball vanished during the walk");
            yield break;
        }
        float moved = Vector3.Distance(ball.transform.position, start);
        float grew = scaler.currentScale - scale0;
        string note = F(
            $"on {on}: walked {walked:0.00} m from {stand:0.00} m off; body contacts {probe.Contacts} (first {probe.First}); rolled {moved:0.00} m, scale {scale0:0.000} to {scaler.currentScale:0.000}"
        );
        if (probe.Contacts == 0)
            Fail("the body never touched the snowball on the walk; " + note);
        else if (moved < SnowMinRoll)
            Fail(F($"the body did not roll the snowball (moved {moved:0.00} m); ") + note);
        else if (grew < 0.01f)
            Fail("the snowball rolled on snow but did not grow; " + note);
        else
            stepNote = note;
    }

    /// <summary>vr.580 (#211): the local body's contacts with the snowball, on its rigidbody (any of the body's own
    /// colliders), so only a roll the body drives passes: not a stray hit, another player, or a knock before the walk.</summary>
    internal sealed class SnowProbe : MonoBehaviour
    {
        public Character Local;
        public int Contacts;
        public string First = "none";

        void OnCollisionEnter(Collision k) => Seen(k);

        void OnCollisionStay(Collision k) => Seen(k);

        void Seen(Collision k)
        {
            if (Local == null || k.collider.GetComponentInParent<Character>() != Local)
                return;
            if (Contacts++ == 0)
            {
                var part = k.collider.GetComponentInParent<Bodypart>();
                First = part != null ? part.partType.ToString() : k.collider.name;
            }
        }
    }

    /// <summary>The nearest near-level snow or ice hit on a <paramref name="grid"/> m grid within
    /// <paramref name="radius"/> m of <paramref name="from"/>, by the game's own snow test (Snowball.cs:308-325). Past
    /// <see cref="SnowSearch"/> it casts from 200 m up, as <see cref="SnowSlope"/> does: Alpine ground that far off
    /// rises well above the 20 m a near cast starts from. <paramref name="iceOk"/> false takes only a snow material.</summary>
    static bool SnowGround(
        Vector3 from,
        float radius,
        float grid,
        out RaycastHit snow,
        List<Vector3> skip = null,
        bool iceOk = true
    )
    {
        snow = default;
        float best = float.MaxValue;
        int steps = (int)(radius / grid);
        bool far = radius > SnowSearch;
        float up = far ? 200f : 20f;
        for (int x = -steps; x <= steps; x++)
        for (int z = -steps; z <= steps; z++)
        {
            var top = from + new Vector3(x * grid, up, z * grid);
            float d = new Vector2(x, z).sqrMagnitude;
            if (
                d > steps * steps
                || d >= best
                || !Terrain(top, Vector3.down, far ? 400f : 50f, out var hit)
                || hit.normal.y < 0.96f
                || SnowMaterial(hit.collider) is not { } mat
                || (!iceOk && !mat.Contains("snow", StringComparison.OrdinalIgnoreCase))
                || Near(skip, hit.point)
            )
                continue;
            best = d;
            snow = hit;
        }
        return best < float.MaxValue;
    }

    /// <summary>Whether <paramref name="p"/> lies within <see cref="SnowSpotGap"/> of one of <paramref name="spots"/>.</summary>
    static bool Near(List<Vector3> spots, Vector3 p)
    {
        if (spots == null)
            return false;
        foreach (var s in spots)
            if (Vector3.Distance(s, p) < SnowSpotGap)
                return true;
        return false;
    }

    /// <summary>The material name when <paramref name="col"/> counts as snow to the game (Snowball.cs:308-325),
    /// else null.</summary>
    static string SnowMaterial(Collider col)
    {
        var go = col.gameObject;
        if (
            (go.layer != LayerMask.NameToLayer("Terrain") && !go.CompareTag("Stone1"))
            || !go.TryGetComponent<Renderer>(out var r)
            || r.sharedMaterial == null
        )
            return null;
        string mat = r.sharedMaterial.name.ToLowerInvariant();
        return
            mat.Contains("snow", StringComparison.Ordinal)
            || mat.Contains("ice", StringComparison.Ordinal)
            ? r.sharedMaterial.name
            : null;
    }

    /// <summary>
    /// A level pad under <paramref name="spot"/>, its top at the highest ground within <paramref name="reach"/> of it
    /// (the ball's radius), removed at the step's restore; returns the top's height. On a slope the grown ball rolls
    /// on: the game's braking restarts while it moves at <c>minimumSpeedToGrow</c> or more (Snowball.cs:183-198), and
    /// the beach rolled it at 0.18 m/s for 4.5 s. The pad is only a contact patch (0.4 m each way), so its raised
    /// edge stays clear of the feet on any heading.
    /// </summary>
    float LevelPad(Vector3 spot, float reach)
    {
        const float half = 0.4f;
        float top = float.NegativeInfinity;
        for (int x = -1; x <= 1; x++)
        for (int z = -1; z <= 1; z++)
            if (
                Terrain(spot + new Vector3(x * reach, 1f, z * reach), Vector3.down, 3f, out var hit)
            )
                top = Mathf.Max(top, hit.point.y);
        if (float.IsNegativeInfinity(top))
            top = spot.y - PropDrop;
        PadAt(new Vector3(spot.x, top, spot.z), half, "Map");
        return top;
    }

    /// <summary>A level square slab on <paramref name="layer"/>, the middle of its top at <paramref name="top"/>,
    /// removed at the step's restore.</summary>
    GameObject PadAt(Vector3 top, float half, string layer)
    {
        var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pad.name = "PeakXR_SnowPad";
        pad.layer = LayerMask.NameToLayer(layer);
        pad.transform.SetPositionAndRotation(top + Vector3.down * 0.2f, Quaternion.identity);
        pad.transform.localScale = new Vector3(half * 2f, 0.4f, half * 2f);
        Physics.SyncTransforms();
        OnRestore(() =>
        {
            if (pad != null)
                UnityEngine.Object.Destroy(pad);
        });
        return pad;
    }

    /// <summary>
    /// vr.580's own level snow (#319): a slab <see cref="SnowPadHalf"/> m each way, 8-24 m from <paramref name="from"/>
    /// so it lands clear of the player, its top over the highest ground under it (it floats over the rest of a slope)
    /// and nothing solid in the 2.5 m above. The game's own test takes it for snow: the Terrain layer and a material
    /// named for it (Snowball.cs:308-325). <paramref name="spot"/> is the middle of its top; false with no such place.
    /// </summary>
    bool SnowPad(Vector3 from, out Vector3 spot)
    {
        const float clear = 2.5f;
        for (float away = 8f; away <= 24f; away += 8f)
        for (int yaw = 0; yaw < 360; yaw += 45)
        {
            spot = from + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * away;
            float top = float.NegativeInfinity;
            for (float x = -SnowPadHalf; x <= SnowPadHalf; x += 0.5f)
            for (float z = -SnowPadHalf; z <= SnowPadHalf; z += 0.5f)
                if (Terrain(spot + new Vector3(x, 20f, z), Vector3.down, 50f, out var hit))
                    top = Mathf.Max(top, hit.point.y);
            if (float.IsNegativeInfinity(top))
                continue;
            spot.y = top;
            if (
                Physics.CheckBox(
                    spot + Vector3.up * (0.05f + clear * 0.5f),
                    new Vector3(SnowPadHalf, clear * 0.5f, SnowPadHalf),
                    Quaternion.identity,
                    HelperFunctions.AllPhysicalExceptCharacter,
                    QueryTriggerInteraction.Ignore
                )
            )
                continue;
            var look = PadAt(spot, SnowPadHalf, "Terrain").GetComponent<Renderer>();
            // The instance, so the shared default material keeps its name; it goes with the pad.
            var snow = look.material;
            snow.name = "PeakXR_snow";
            OnRestore(() => UnityEngine.Object.Destroy(snow));
            return true;
        }
        spot = default;
        return false;
    }

    /// <summary>
    /// vr.581: a ground snowball grown past <c>maxScaleToPickUp</c> (Snowball.cs:70) blocks interaction
    /// (<c>item.blockInteraction</c>, Snowball.cs:176-177), so the grip is refused as in vanilla, and that hand
    /// gets the haptic-only Too heavy deny (#211: before, the grab search skipped the ball and said nothing). The
    /// scale is set once <c>ItemScaleSyncer.InitScale</c> has run from both Starts
    /// (ItemScaleSyncer.cs:21-42, Snowball.cs:124-148), which would overwrite an earlier value; the syncer's Update
    /// applies it to the transform (ItemScaleSyncer.cs:44-70), which grows the physics sphere. The mass stays light:
    /// <c>UpdateMass</c> runs only on a state change or a snowy growth (Snowball.cs:234-265, :303-304). A Character-layer
    /// contact makes the ball non-kinematic again (Snowball.cs:214-232), so it must rest clear of the body.
    /// </summary>
    IEnumerator SnowTooHeavyStep()
    {
        var prefab = FindItem(SandboxActions.Items, "Snowball");
        var prefabSnow = prefab != null ? prefab.GetComponentInChildren<Snowball>(true) : null;
        if (prefabSnow == null)
        {
            Fail("could not set up: no Snowball item");
            yield break;
        }
        AccessTools.FieldRef<Snowball, float> maxRef;
        AccessTools.FieldRef<Snowball, SphereCollider> sphereRef;
        try
        {
            maxRef = GameMember.Field<Snowball, float>("maxScaleToPickUp");
            sphereRef = GameMember.Field<Snowball, SphereCollider>("physicalCollider");
        }
        catch (MissingFieldException e)
        {
            Fail("could not set up: " + e.Message);
            yield break;
        }
        var prefabSphere = sphereRef(prefabSnow);
        if (prefabSphere == null)
        {
            Fail("could not set up: the Snowball prefab has no physicalCollider");
            yield break;
        }
        float target = maxRef(prefabSnow) + 0.2f;
        // A fresh ball starts at scale 1; clear of the body by 0.5 m once grown.
        float bigRadius = prefabSphere.radius * prefabSphere.transform.lossyScale.x * target;
        var spot = GroundAhead(bigRadius + 0.5f);
        float groundY = LevelPad(spot, bigRadius);
        spot.y = groundY + PropDrop;
        var ball = SpawnTestItem("Snowball", spot);
        if (ball == null)
            yield break;
        ushort id = ball.itemID;
        var scaler = ball.GetComponent<ItemScaleSyncer>();
        var snowball = ball.GetComponentInChildren<Snowball>(true);
        var sphere = snowball != null ? sphereRef(snowball) : null;
        if (scaler == null || sphere == null)
        {
            Fail(
                "could not set up: the spawned Snowball has no ItemScaleSyncer or physicalCollider"
            );
            yield break;
        }
        // Both Starts and the 0.2 s Update grace first (Snowball.cs:162-166); a scale set before InitScale is lost.
        yield return null;
        yield return null;
        yield return Wait(0.25f);
        if (ball == null)
        {
            Fail("could not set up: the snowball vanished");
            yield break;
        }
        scaler.currentScale = target;
        yield return null;
        if (Mathf.Abs(scaler.currentScale - target) > 0.001f)
        {
            Fail(F($"could not set up: scale did not stick ({scaler.currentScale:0.000})"));
            yield break;
        }
        // Grown around its pivot, the sphere now reaches into the ground: lift it to rest just over it, then let go.
        float radius = sphere.radius * sphere.transform.lossyScale.x;
        float bottom = sphere.transform.TransformPoint(sphere.center).y - radius;
        var up = Vector3.up * (groundY + 0.03f - bottom);
        ball.transform.position += up;
        ball.rig.position += up;
        ball.rig.isKinematic = false;
        yield return Wait(0.5f);
        yield return WaitFor(
            () =>
                ball == null
                || (
                    ball.blockInteraction
                    && (ball.rig.isKinematic || ball.rig.linearVelocity.magnitude < 0.05f)
                ),
            4f
        );
        if (
            ball == null
            || !ball.blockInteraction
            || !(ball.rig.isKinematic || ball.rig.linearVelocity.magnitude < 0.05f)
        )
        {
            Fail(
                ball == null
                    ? "could not set up: the big snowball vanished"
                    : F(
                        $"could not set up: big snowball never blocked interaction ({ball.blockInteraction}) or never settled ({ball.rig.linearVelocity.magnitude:0.00} m/s)"
                    )
            );
            yield break;
        }
        var rest = ball.transform.position;
        const bool left = false;
        LookAtHand(left);
        float mark = CueMark();
        var eye = VRRig.Instance.Head.position;
        var near = sphere.ClosestPoint(eye);
        yield return ReachDown(left, () => near, 0.6f);
        yield return GripTo(left, 1f, 0.1f);
        if (ball != null && Vector3.Distance(ball.transform.position, rest) > 0.3f)
        {
            Fail(
                F(
                    $"could not set up: big snowball moved {Vector3.Distance(ball.transform.position, rest):0.00} m before the grip"
                )
            );
            yield break;
        }
        yield return WaitFor(() => HeldItem() != null && HeldItem().itemID == id, 1f);
        string note = F(
            $"scale {target:0.00} (radius {radius:0.00} m), kinematic {ball != null && ball.rig.isKinematic}, hand {Vector3.Distance(VRRig.Instance.Hand(left).position, near):0.00} m from its surface"
        );
        if (HeldItem() != null && HeldItem().itemID == id)
        {
            Fail("the game let the hand pick up a snowball past maxScaleToPickUp; " + note);
            yield break;
        }
        if (!Affordance.Enabled)
        {
            Note("cue not checked: ui.affordance off; " + note);
            yield break;
        }
        // The window counts from the mark, which is before the reach and the 1 s hold check.
        yield return ExpectBuzz(left, DenyReason.TooHeavy, mark);
        Note(note);
    }
}
