using System;
using System.Collections.Generic;
using PeakXR.Core;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.UI.Guide;

/// <summary>Climbing the rock and a rope, setting a piton and hanging from it, at the island's cliff.</summary>
internal sealed class LessonClimbing : LessonStation
{
    internal const string SpikeName = "ClimbingSpike";

    /// <summary>The airport wall's own kind of anchor, in the game's Resources.</summary>
    private const string AnchorName = "RopeAnchorWithRope";

    /// <summary>From the cliff's middle to the rope, counter-clockwise: away from the board and the ramp, and off the rock
    /// climb.</summary>
    internal const float RopeSide = -2f;

    /// <summary>The rope's anchor under the cliff's top edge.</summary>
    private const float AnchorDown = 0.3f;

    /// <summary>What stays free between the rope's end and the ground.</summary>
    private const float RopeClear = 0.5f;

    /// <summary>From one rope segment's middle to the next (m): <c>Rope.spacing</c> 0.75 plus the joint's 0.5, in the space of
    /// a segment scaled to 0.35. The game itself counts 17 m for 40 of them (BrokenRopeCheck.cs:16).</summary>
    private const float SegmentLength = 0.4375f;

    /// <summary>From the last segment's middle to its end (m).</summary>
    private const float SegmentHalf = 0.35f;

    /// <summary>The share of the newest segment that is spooled out. The game puts a new one in under the topmost and lowers
    /// it by the fraction of <c>Rope.Segments</c> (Rope.cs:174-182): with none it stays above the topmost and in the way of the
    /// next one, and the rope hangs 0.5 m shorter and bent.</summary>
    private const float SpooledOut = 0.99f;

    private const float RockRise = 1.5f;
    private const float RopeRise = 1f;
    private const float HangSeconds = 0.5f;

    /// <summary>Where the hints on the rock stand, and a piton goes in, over the ground (m).</summary>
    private const float ChestHeight = 1.4f;

    private readonly HashSet<ClimbHandle> handlesBefore = new();
    private Item spike;
    private Vector3 spikeSpot;
    private RaycastHit rock;
    private RopeAnchorWithRope anchor;
    private ClimbHandle piton;
    private string step;
    private bool climbing;
    private float climbFrom;
    private float risen;
    private int spikes;
    private float hung;

    public LessonClimbing()
        : base(LessonId.Climbing) { }

    /// <summary>Level, from the standing spot to the rock.</summary>
    internal static Vector3 Outward => IslandBuild.OnCliff(1f, 0f) - IslandBuild.World(0f, 0f);

    protected override void Enter(string step)
    {
        this.step = step;
        climbing = false;
        risen = 0f;
        hung = 0f;
        switch (step)
        {
            case "rock":
                SetOut();
                break;
            case "piton":
                handlesBefore.Clear();
                handlesBefore.UnionWith(Find<ClimbHandle>());
                spikes = Body.data.climbingSpikeCount;
                PutUnlessHad(spike, spikeSpot);
                break;
            case "hang" when piton == null:
                piton = SetPiton();
                break;
        }
    }

    /// <summary>The lesson's first step: the rope takes its time to spool out (<c>RopeAnchorWithRope.spoolOutTime</c>,
    /// 5 s). The piton comes with its step, so it is not in the climber's way.</summary>
    private void SetOut()
    {
        spike = Kind(SpikeName);
        spikeSpot = Ahead(1f, -12f);
        if (!Face(Stand + Vector3.up * ChestHeight, out rock))
            Plugin.Log.LogWarning("[ui.guide] no rock before the climbing station");
        HangRope();
    }

    private static bool Face(Vector3 from, out RaycastHit hit) =>
        Physics.Raycast(
            from,
            Outward,
            out hit,
            5f,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );

    /// <summary>Hung as the game's launcher hangs its own on a wall (RopeAnchorProjectile.cs:54): up is down the rock, right
    /// is out of it. Cut to the cliff before it spawns; whole, most of it would lie on the sand.</summary>
    private void HangRope()
    {
        // Behind the face, where the sheer step has ended; the ground is the one before it.
        float edge = IslandBuild.OnCliff(TrainingIsland.CliffFace + 0.8f, RopeSide).y;
        var ground = IslandBuild.OnCliff(TrainingIsland.CliffFace - 3f, RopeSide);
        if (!Face(new Vector3(ground.x, edge - AnchorDown, ground.z), out var hit))
        {
            Plugin.Log.LogWarning("[ui.guide] no rock to hang the rope on");
            return;
        }
        var outward = Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized;
        var go = PhotonNetwork.Instantiate(
            AnchorName,
            hit.point,
            Quaternion.LookRotation(Vector3.Cross(outward, Vector3.down), Vector3.down),
            0
        );
        if (go == null || !go.TryGetComponent(out anchor))
        {
            Plugin.Log.LogWarning("[ui.guide] no " + AnchorName + " in the game");
            return;
        }
        float hangs = anchor.anchor.anchorPoint.position.y - ground.y - RopeClear;
        anchor.ropeSegmentLength =
            1f + Mathf.Floor((hangs - SegmentHalf) / SegmentLength) + SpooledOut;
        anchor.SpawnRope();
    }

    /// <summary>For the player who skipped setting one: as the game puts its own in (CharacterItems.cs:1080).</summary>
    private ClimbHandle SetPiton()
    {
        if (
            rock.collider == null
            || spike == null
            || !spike.TryGetComponent<ClimbingSpikeComponent>(out var kind)
        )
            return null;
        var go = PhotonNetwork.InstantiateItemRoom(
            kind.hammeredVersionPrefab.name,
            rock.point,
            Quaternion.LookRotation(-rock.normal, Vector3.up)
        );
        return go != null ? go.GetComponentInChildren<ClimbHandle>() : null;
    }

    internal override bool Done(string step, float dt)
    {
        var data = Body.data;
        switch (step)
        {
            case "rock":
                Climb(data.isClimbing, Body.Center.y);
                return risen >= RockRise;
            case "rope":
                // The point on the rope and not the body, which the game lifts to the hands as they take it.
                bool on = data.isRopeClimbing && data.heldRope != null;
                Climb(on, on ? data.heldRope.climbingAPI.GetPosition(data.ropePercent).y : 0f);
                return risen >= RopeRise;
            case "piton":
                Keep(spike, spikeSpot, dt);
                return PitonSet(data.climbingSpikeCount);
            case "hang":
                hung = data.currentClimbHandle != null ? hung + dt : 0f;
                return hung >= HangSeconds;
            default:
                throw new ArgumentOutOfRangeException(nameof(step), step, null);
        }
    }

    /// <summary>How far this climb has come since it began, or since the step did.</summary>
    private void Climb(bool on, float height)
    {
        if (on && !climbing)
            climbFrom = height;
        climbing = on;
        risen = on ? height - climbFrom : 0f;
    }

    /// <summary>Looks for the new handle only when a piton has left the pockets: the game takes it out in the same call that
    /// puts the handle up (CharacterItems.cs:1078-1097), and a search every frame would allocate.</summary>
    private bool PitonSet(int now)
    {
        bool fewer = now < spikes;
        spikes = now;
        if (!fewer)
            return false;
        foreach (var handle in Find<ClimbHandle>())
            if (Near(handle) && !handlesBefore.Contains(handle))
            {
                piton = handle;
                return true;
            }
        return false;
    }

    internal override float Partial =>
        step switch
        {
            "rock" => Mathf.Clamp01(risen / RockRise),
            "rope" => Mathf.Clamp01(risen / RopeRise),
            "hang" => Mathf.Clamp01(hung / HangSeconds),
            _ => 0f,
        };

    internal override LessonTarget? Target
    {
        get
        {
            switch (step)
            {
                case "rock" when !climbing:
                    return OnRock();
                case "rope" when !climbing && RopeHold() is { } hold:
                    return new LessonTarget(hold.position, 0.1f, Hint);
                case "piton":
                    return Holding(spike) ? OnRock() : At(Nearest(spike), 0.3f);
                case "hang" when hung <= 0f && piton != null:
                    return new LessonTarget(piton.Center(), 0.15f, Hint);
                default:
                    return null;
            }
        }
    }

    private LessonTarget? OnRock() =>
        rock.collider != null ? new LessonTarget(rock.point, 0.15f, Hint) : null;

    /// <summary>The rope's segment nearest to the eyes, the one to reach for; null without a rope.</summary>
    private Transform RopeHold()
    {
        if (anchor == null || anchor.rope == null)
            return null;
        var eye = Rig.Head.position;
        Transform best = null;
        float least = float.MaxValue;
        foreach (var segment in anchor.rope.GetRopeSegments())
        {
            float d = segment != null ? (segment.position - eye).sqrMagnitude : float.MaxValue;
            if (d >= least)
                continue;
            least = d;
            best = segment;
        }
        return best;
    }
}
