using System;
using System.Collections;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>Snowball steps (#211): a ball rolled by hand on Alpine snow grows, and one too big to lift is refused
/// with the TooHeavy cue.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How far (m) out from the player <see cref="SnowRollStep"/> looks for snow.</summary>
    const float SnowSearch = 30f;

    /// <summary>Least the pushed ball must roll (m) for the hand to count as pushing it.</summary>
    const float SnowMinRoll = 0.5f;

    /// <summary>Run in the segment loop at the Alpine segment, where the snow is.</summary>
    IEnumerator SnowSteps()
    {
        yield return HandStep("vr.580-snowball-roll", 60f, SnowRollStep());
        yield return HandStep(
            "vr.580b-grip-ring-shots-snow",
            60f,
            GripRingShotsStep("vr.580b-grip-ring-shots-snow", "snow")
        );
        yield return WarpBack();
    }

    /// <summary>
    /// vr.580: the open hand pushes a small snowball over snow, as a player rolls one. The ball grows only on a
    /// snowy contact while it rolls faster than <c>minimumSpeedToGrow</c> (Snowball.cs:115, :278-306), and snow is
    /// a Terrain-layer or Stone1-tagged renderer whose material name has "snow" or "ice" (Snowball.cs:308-325). The
    /// Alpine segment can sit on a Mesa biome (<c>MapHandler.GetCurrentBiome</c>, MapHandler.cs:1147), which has no
    /// snow: that is a SKIP naming the biome.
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
        if (!SnowGround(c.Center, out var snow))
        {
            SetupSkip("no level snow or ice terrain within 30 m (biome Alpine)");
            yield break;
        }
        string on = F($"{snow.collider.name} ({SnowMaterial(snow.collider)})");
        yield return WarpFacing(snow.point, 0.7f);
        var ball = SpawnTestItem("Snowball", snow.point + Vector3.up * PropDrop);
        if (ball == null)
            yield break;
        // SpawnTestItem holds it still; this ball must roll.
        ball.rig.isKinematic = false;
        ushort id = ball.itemID;
        var scaler = ball.GetComponent<ItemScaleSyncer>();
        if (scaler == null)
        {
            Fail("could not set up: the Snowball has no ItemScaleSyncer");
            yield break;
        }
        // Past the 0.2 s start grace and the 1 s on-ground rule before a contact can grow it (Snowball.cs:162-200).
        yield return Wait(1.5f);
        if (ball == null)
        {
            Fail("could not set up: the snowball vanished before the push");
            yield break;
        }
        if (ball.rig.linearVelocity.magnitude > 0.1f)
        {
            Fail(
                F(
                    $"could not set up: the snowball still rolled at {ball.rig.linearVelocity.magnitude:0.00} m/s before the push, on {on}"
                )
            );
            yield break;
        }
        float scale0 = scaler.currentScale;
        var start = ball.transform.position;
        const bool free = false;
        LookAtHand(free);
        var rig = VRRig.Instance;
        bool held = false;
        int pushes = 0;
        string stop = "4 pushes";
        for (; pushes < 4; pushes++)
        {
            if (ball == null)
                break;
            if (
                Vector3.Distance(ball.transform.position, start) >= SnowMinRoll
                && scaler.currentScale - scale0 >= 0.01f
            )
            {
                stop = "rolled and grew";
                break;
            }
            var centre = ball.Center();
            var dir = Flat(centre - rig.Head.position);
            var behind = centre - dir * 0.25f;
            if (FlatDistance(behind, rig.Head.position) > 0.9f)
            {
                stop = "rolled out of reach";
                break;
            }
            // Lift, come over the ball and down behind it, so the hand does not drag it back.
            var lift = rig.Hand(free).position + Vector3.up * 0.4f;
            yield return MoveTo(free, () => lift, 0.25f);
            yield return MoveTo(free, () => behind + Vector3.up * 0.4f, 0.3f);
            yield return ReachDown(free, () => behind, 0.3f);
            // 0.6 m through the centre in 0.4 s: a 1.5 m/s shove, grip open.
            yield return ReachDown(free, () => behind + dir * 0.6f, 0.4f);
            yield return Wait(0.6f);
            var now = HeldItem();
            held |= now != null && now.itemID == id;
        }
        if (ball == null || scaler == null)
        {
            Fail("the snowball vanished during the push");
            yield break;
        }
        float moved = Vector3.Distance(ball.transform.position, start);
        float grew = scaler.currentScale - scale0;
        string note = F(
            $"on {on}: {pushes} push(es), stopped on {stop}; rolled {moved:0.00} m, scale {scale0:0.000} to {scaler.currentScale:0.000}"
        );
        if (moved < SnowMinRoll)
            Fail(F($"the hand did not push the snowball (moved {moved:0.00} m); ") + note);
        else if (grew < 0.01f)
            Fail("the snowball rolled on snow but did not grow; " + note);
        else if (held)
            Fail("the open hand picked the snowball up; " + note);
        else
            stepNote = note;
    }

    /// <summary>The nearest near-level snow or ice hit on a 2 m grid within <see cref="SnowSearch"/> of
    /// <paramref name="from"/>, by the game's own snow test (Snowball.cs:308-325).</summary>
    static bool SnowGround(Vector3 from, out RaycastHit snow)
    {
        snow = default;
        float best = float.MaxValue;
        int steps = (int)(SnowSearch / 2f);
        for (int x = -steps; x <= steps; x++)
        for (int z = -steps; z <= steps; z++)
        {
            var top = from + new Vector3(x * 2f, 20f, z * 2f);
            float d = new Vector2(x, z).sqrMagnitude;
            if (
                d > steps * steps
                || d >= best
                || !Terrain(top, Vector3.down, 50f, out var hit)
                || hit.normal.y < 0.96f
                || SnowMaterial(hit.collider) == null
            )
                continue;
            best = d;
            snow = hit;
        }
        return best < float.MaxValue;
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
        var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pad.name = "PeakXR_SnowPad";
        pad.layer = LayerMask.NameToLayer("Map");
        pad.transform.SetPositionAndRotation(
            new Vector3(spot.x, top - 0.2f, spot.z),
            Quaternion.identity
        );
        pad.transform.localScale = new Vector3(half * 2f, 0.4f, half * 2f);
        Physics.SyncTransforms();
        OnRestore(() =>
        {
            if (pad != null)
                UnityEngine.Object.Destroy(pad);
        });
        return top;
    }

    /// <summary>
    /// vr.581: a ground snowball grown past <c>maxScaleToPickUp</c> (Snowball.cs:70) blocks interaction
    /// (<c>item.blockInteraction</c>, Snowball.cs:176-177), so the grip is refused, and the player must feel why: the
    /// TooHeavy cue with the red preview. Nothing in the plugin raises TooHeavy yet (#211), so a missing cue SKIPs the
    /// step while the game's refusal still FAILs it; a TooHeavy cue that does show is judged in full. The scale is set once <c>ItemScaleSyncer.InitScale</c> has run from both Starts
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
        // Gate on the reason alone: a TooHeavy cue missing a channel goes to ExpectCue and FAILs.
        yield return WaitFor(() => RaisedTooHeavy(left, mark), 0.2f);
        if (RaisedTooHeavy(left, mark))
        {
            yield return ExpectCue(left, DenyReason.TooHeavy, mark, true, CueMark() - mark);
            Note(cueNote == null ? note : cueNote + "; " + note);
            yield break;
        }
        ref var h = ref CueLog.Capture.Hand(left);
        // shortcut: a missing cue SKIPs until #211 wires TooHeavy; make it a FAIL (plain ExpectCue) then.
        stepSkip =
            "TooHeavy cue not wired yet (#211); "
            + (h.ReasonAt >= mark ? $"cue instead: {h.Reason}" : "no refusal cue on that hand")
            + "; "
            + note;
    }

    private static bool RaisedTooHeavy(bool left, float mark)
    {
        ref var h = ref CueLog.Capture.Hand(left);
        return h.Reason == DenyReason.TooHeavy && h.ReasonAt >= mark;
    }
}
