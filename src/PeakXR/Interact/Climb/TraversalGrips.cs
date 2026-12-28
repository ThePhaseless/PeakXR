using System;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using UnityEngine;

namespace PeakXR.Interact.Climb;

/// <summary>
/// A grip that closes on a rope, vine or piton handle the game would not let the player take. The hand-picked grab
/// only offers what <c>IsInteractible</c> accepts, so without this the grip fell through to a wall climb or a
/// head-aimed interact with no cue. This extension takes the grip and says why (<see cref="TraversalRefusal"/>):
/// <list type="bullet">
/// <item>rope (RopeSegment.cs:49-58): not anchored, segment too far from vertical, out of stamina;</item>
/// <item>capsule vine (JungleVine.cs:96-108): out of stamina;</item>
/// <item>handle (ClimbHandle.cs:99-102): someone else hangs there.</item>
/// </list>
/// The rope's and vine's 0.2 s regrab timeout (CharacterRopeHandling.cs:31, CharacterVineClimbing.cs:44) takes the
/// grip with a TooSoon tick: the game drops that grab (RopeSegment.cs:41) and a closed fist would hang on nothing.
/// Geometry decides "on the line" (<see cref="ClimbHands.NearRope"/>), so a grip on the wall beside a rope still climbs
/// the wall.
/// </summary>
internal sealed class TraversalGrips : IGripExtension
{
    public static readonly TraversalGrips Instance = new();

    /// <summary>Overlap radius that finds a line's colliders: vine triggers sit <c>colliderOffset</c> above the drawn
    /// vine (JungleVine.cs:286-297), so the search is wider than the grip radius.</summary>
    private const float SearchRadius = 0.5f;

    private const float VineRise = 1.5f;

    // Jungle and camp scenes put many trigger and prop colliders around the hand: room for all of them, so the line is
    // not cut off the end of the list. A full list grows (once, kept for the session) and the check runs again.
    private static Collider[] hits = new Collider[128];

    private const int MaxHits = 1024;

    // The player's own ragdoll and other players sit on the Character layer and hold no line or handle: left out, the
    // per-frame preview skips their bone walks.
    private static int mask;

    // A failing check runs every frame per open hand: logged once per hand until that hand's check succeeds again.
    private static bool faultedLeft;
    private static bool faultedRight;

    /// <summary>What the last grip check found, for self-test notes (vr.57-59).</summary>
    internal static string LastNote = "";

    private DenyReason reason;
    private Vector3 spot;
    private Component tint;
    private DenyHint hint;

    // The last vine looked at, for LastNote.
    private float vineGap = float.PositiveInfinity;
    private bool vineCapsule;

    public bool ClaimPress(in GripHookContext ctx)
    {
        tint = null;
        hint = default;
        vineGap = float.PositiveInfinity;
        reason = DenyReason.None;
        if (ctx.ThisHandHolds || !InteractConfig.Instance.PhysicalGrab)
            return false;
        try
        {
            bool found = Find(ctx.Character, ctx.HandPosition, note: !ctx.Preview);
            if (ctx.Left)
                faultedLeft = false;
            else
                faultedRight = false;
            return found;
        }
        catch (Exception e)
        {
            if (!(ctx.Left ? faultedLeft : faultedRight))
                Plugin.Log.LogWarning($"[interact.climb] traversal grip check failed: {e.Message}");
            if (ctx.Left)
                faultedLeft = true;
            else
                faultedRight = true;
            return false;
        }
    }

    public void BeginPress(in GripHookContext ctx)
    {
        switch (reason)
        {
            case DenyReason.None:
                // The regrab timeout: the game drops this grab, so the fist would close on nothing.
                Affordance.DenyAtHand(ctx.Left, DenyReason.TooSoon);
                break;
            case DenyReason.NoStamina:
                Affordance.DenyStamina(ctx.Left, spot);
                break;
            default:
                // Only a rope is too flat here (TraversalRefusal.Rope): the stock text is about a wall.
                Affordance.Deny(
                    ctx.Left,
                    spot,
                    reason,
                    hint,
                    tint,
                    reason == DenyReason.TooFlat ? HintText.RopeTooFlat : null
                );
                break;
        }
        tint = null;
    }

    public bool EndPress(in GripHookContext ctx) => true;

    public bool TryHeldRelease(in GripHookContext ctx) => false;

    /// <summary>A refused (or timed-out) line or handle under the hand; fills <see cref="reason"/>.</summary>
    private bool Find(Character c, Vector3 pos, bool note)
    {
        // Up to VineRise above the hand: a vine's trigger capsules sit colliderOffset above the drawn vine the hand
        // holds, more than SearchRadius on some vines (run 34's vr.59 found none).
        if (mask == 0)
            mask = Physics.AllLayers & ~HelperFunctions.CharacterMask.value;
        int n;
        while (true)
        {
            n = Physics.OverlapCapsuleNonAlloc(
                pos,
                pos + Vector3.up * VineRise,
                SearchRadius,
                hits,
                mask,
                QueryTriggerInteraction.Collide
            );
            if (n < hits.Length || hits.Length >= MaxHits)
                break;
            hits = new Collider[hits.Length * 2];
        }
        bool found = false;
        bool outOfStamina = PhysicalInteraction.OutOfStamina(c);
        int ropes = 0,
            vines = 0,
            handles = 0;
        // The game takes the segment at the hand (RopeSegment.IsInteractible is per segment, RopeSegment.cs:49-58), so
        // only the nearest one is judged: a kinked segment elsewhere in the search radius refused a grip on an 18 deg
        // segment as TooFlat (#115).
        RopeSegment nearestSegment = null;
        float nearestSq = float.PositiveInfinity;
        // A vine's many capsules come in a row: the vine is judged once, not once per capsule. A handle too: its
        // surface distance walks its colliders.
        JungleVine judged = null;
        ClimbHandle judgedHandle = null;
        for (int i = 0; i < n && !found; i++)
        {
            var col = hits[i];
            hits[i] = null;
            if (col == null)
                continue;
            if (col.TryGetComponent<RopeSegment>(out var segment))
            {
                ropes++;
                float sq = (segment.transform.position - pos).sqrMagnitude;
                if (sq < nearestSq)
                {
                    nearestSq = sq;
                    nearestSegment = segment;
                }
            }
            else if (col.GetComponentInParent<ClimbHandle>() is { } handle)
            {
                handles++;
                if (!ReferenceEquals(handle, judgedHandle))
                    found = Handle(c, handle, pos);
                judgedHandle = handle;
            }
            else if (col.GetComponentInParent<JungleVine>() is { } vine)
            {
                vines++;
                if (!ReferenceEquals(vine, judged))
                    found = Vine(c, vine, pos, outOfStamina);
                judged = vine;
            }
        }
        if (!found && nearestSegment != null)
            found = Rope(c, nearestSegment, pos, outOfStamina);
        for (int i = 0; i < n; i++)
            hits[i] = null;
        if (!note)
            return found;
        string rope = !found && Diagnostics.DebugLog.Verbose ? NearestRope(pos) : "";
        LastNote = System.FormattableString.Invariant(
            $"grip check: {n} colliders, rope {ropes}, vine {vines} (capsule {vineCapsule}, hand {vineGap:0.00} m off it), handle {handles}; out of stamina {outOfStamina}; claimed {found} ({reason}){rope}"
        );
        if (Diagnostics.DebugLog.Verbose)
            Plugin.Log.LogInfo("[interact.traversal] " + LastNote);
        return found;
    }

    /// <summary>The rope line nearest the hand in the whole scene (#453): the 0.5 m search above sees none farther out,
    /// so a "rope does not work" report shows whether a rope was there, how far, and whether this client has its
    /// segments. Once per unclaimed press with debug mode on, never per frame (as ClimbHands.Breakable).</summary>
    private static string NearestRope(Vector3 pos)
    {
        var ropes = UnityEngine.Object.FindObjectsByType<Rope>(FindObjectsSortMode.None);
        Rope best = null;
        float gap = float.PositiveInfinity;
        int bare = 0;
        for (int i = 0; i < ropes.Length; i++)
        {
            if (ropes[i] == null)
                continue;
            float g = ClimbHands.RopeDistance(ropes[i], pos);
            if (float.IsInfinity(g))
                bare++;
            else if (g < gap)
            {
                best = ropes[i];
                gap = g;
            }
        }
        if (ropes.Length == 0)
            return "; no rope in the scene";
        if (best == null)
            return System.FormattableString.Invariant(
                $"; {ropes.Length} ropes, none with segments on this client"
            );
        var segments = best.GetRopeSegments();
        var view = best.photonView;
        return System.FormattableString.Invariant(
            $"; nearest rope line {gap:0.00} m ({ropes.Length} ropes, {bare} without segments on this client; that one {(segments != null ? segments.Count : 0)} segments, climbable {best.isClimbable}, {(view == null ? "no view" : view.IsMine ? "mine" : "remote")}, {best.attachmenState})"
        );
    }

    private bool Rope(Character c, RopeSegment segment, Vector3 pos, bool outOfStamina)
    {
        var rope = segment.rope;
        var d = c.data;
        if (
            rope == null
            || (d.isRopeClimbing && d.heldRope == rope)
            || !ClimbHands.NearRope(rope, pos, ClimbHands.LineRadius)
        )
            return false;
        var handling = c.refs.ropeHandling;
        reason = TraversalRefusal.Rope(
            segment.GetAngle(),
            handling.maxRopeAngle,
            rope.isClimbable,
            outOfStamina
        );
        spot = segment.transform.position;
        tint = rope;
        // Would work once fixed: the rope's first segment, the end that anchors it.
        if (reason == DenyReason.Unanchored && Affordance.Hints)
        {
            var segments = rope.GetRopeSegments();
            if (segments != null && segments.Count > 0 && segments[0] != null)
                hint = DenyHint.On(segments[0]);
        }
        return reason != DenyReason.None || !handling.canInteractWithRope;
    }

    private bool Vine(Character c, JungleVine vine, Vector3 pos, bool outOfStamina)
    {
        var d = c.data;
        vineGap = ClimbHands.VineDistance(vine, pos);
        vineCapsule = vine.colliderType == JungleVine.ColliderType.Capsule;
        if (
            !vineCapsule
            || (d.isVineClimbing && d.heldVine == vine)
            || vineGap > ClimbHands.LineRadius
        )
            return false;
        reason = TraversalRefusal.Vine(outOfStamina);
        spot = pos;
        tint = vine;
        return reason != DenyReason.None || !c.refs.vineClimbing.canInteractVine;
    }

    private bool Handle(Character c, ClimbHandle handle, Vector3 pos)
    {
        // To the handle's surface, as the grab measures it: the origin can sit at the rock face (VR run 60).
        if (PhysicalInteraction.HandleSurfaceDistance(handle, pos) > ClimbHands.HandleRadius * 1.5f)
            return false;
        reason = TraversalRefusal.Handle(handle.hanger != null, handle.hanger == c);
        spot = handle.transform.position;
        tint = handle;
        return reason != DenyReason.None;
    }
}
