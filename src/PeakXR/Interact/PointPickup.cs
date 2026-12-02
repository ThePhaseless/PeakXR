using System;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace PeakXR.Interact;

/// <summary>
/// The pointed pickup's per-hand pick (#270): which loose item an open hand's aim holds on, kept by the pack panel's
/// stable picker (<see cref="PointPick"/>) so close neighbours never flicker. It only feeds the grip's one decision
/// (<see cref="PhysicalInteraction"/>'s Decide), so the glow and the grab come from the same choice and the pickup is
/// an ordinary GrabItem. Reach and sight are the game's own: the end of its interact sphere cast (<see cref="Reach"/>)
/// from the camera (Interaction.cs:203), and its terrain line check (Interaction.cs:257) from the eyes.
/// </summary>
internal static class PointPickup
{
    private readonly record struct Entry(int Id, Item Item, DenyReason Why, Vector3 At);

    private static readonly Entry NoEntry = new(-1, null, DenyReason.None, default);
    private static readonly ReachOutTracker[] Trackers =
    {
        PointPick.NewTracker(),
        PointPick.NewTracker(),
    };
    private static readonly int[] LastWalkFrame = { -10, -10 };
    private static readonly List<Entry> Offers = new(16);
    private static readonly Entry[] LastArmed = { NoEntry, NoEntry };
    private static readonly NVector3[] Sight = new NVector3[GrabSelector.SightPointCount];

    /// <summary>Items within <see cref="PointPick.Search(float)"/> plus <see cref="NearMargin"/> of the eye that last
    /// rebuilt it (NearCache), so a walk skips a scan of every item in the scene.</summary>
    private static readonly List<Item> Near = new(64);
    private static float nearBuiltAt = float.NegativeInfinity;
    private static Vector3 nearCentre;
    private const float NearSeconds = 0.2f;
    private const float NearMargin = 2f;

    /// <summary>How many walks ran (self-test 01d: none in the flat game).</summary>
    internal static int Walks;

    /// <summary>The item the last walk's aim ray hit, per hand (self-test vr.602's diagnosis).</summary>
    private static readonly Item[] LastOnRay = new Item[2];

    /// <summary>The pointed reach from the eye: as far as the game's own interact cast touches (Interaction.cs:241,
    /// <see cref="PointPick.Reach"/>), from the live prefab values, so both grips take what the game's pick would.</summary>
    internal static float Reach(Interaction ia) => PointPick.Reach(ia.distance, ia.area);

    private static void Clear(int h)
    {
        Trackers[h].Reset();
        LastArmed[h] = NoEntry;
    }

    /// <summary>One frame of this open hand's pick. A frame without a walk starts the next one fresh.</summary>
    internal static void Walk(bool left, Character c, VRRig rig)
    {
        int h = left ? 0 : 1;
        Walks++;
        if (LastWalkFrame[h] < Time.frameCount - 1)
            Clear(h);
        var interaction = Interaction.instance;
        var aim = rig.Aim(left);
        if (interaction == null || aim == null)
        {
            Clear(h);
            return;
        }
        LastWalkFrame[h] = Time.frameCount;
        float reach = Reach(interaction);
        float search = PointPick.Search(reach);
        var eye = PhysicalInteraction.Eye(rig);
        var from = aim.position;
        var dir = aim.forward;
        Item onRay = HandAim.FirstHit(
            c,
            from,
            dir,
            search + 1f,
            out var hit,
            QueryTriggerInteraction.Ignore
        )
            ? hit.collider.GetComponentInParent<Item>()
            : null;
        LastOnRay[h] = onRay;
        RefreshNear(eye, search);
        var tracker = Trackers[h];
        tracker.Begin();
        Offers.Clear();
        foreach (var item in Near)
        {
            if (!Loose(item, c))
                continue;
            var centre = item.Center();
            if ((centre - eye).sqrMagnitude > search * search)
                continue;
            bool isHit = ReferenceEquals(item, onRay);
            float angle = PointPick.Angle(isHit, from.N(), dir.N(), centre.N());
            if (angle > PointPick.Hold)
                continue;
            float eyeDistance = Judge(eye, item, centre, out var at, out bool eyeSees);
            // Only inside the cone: the hand's own line check.
            bool handSees = isHit || PhysicalInteraction.Visible(from, centre, item);
            if (!PointPick.Offered(eyeSees, handSees))
                continue;
            var why = PointPick.Verdict(eyeDistance, reach, eyeSees);
            int id = item.photonView.ViewID;
            tracker.Offer(id, angle, why == DenyReason.None);
            Offers.Add(new Entry(id, item, why, at));
        }
        tracker.Step(1f, 0f, true, Time.unscaledTime);
        // In grace the armed item is not offered: it keeps the verdict of the last walk that offered it.
        int armed = tracker.ArmedFriend;
        if (armed < 0)
            return;
        for (int i = 0; i < Offers.Count; i++)
        {
            if (Offers[i].Id == armed)
            {
                LastArmed[h] = Offers[i];
                break;
            }
        }
    }

    /// <summary>The item this hand's aim holds on, from this frame's walk or the last (the press frame skips it while
    /// the grip is held), with why a grip would be refused and the point the verdict measured.</summary>
    internal static bool Armed(bool left, out Item item, out DenyReason why, out Vector3 point)
    {
        int h = left ? 0 : 1;
        var e = LastArmed[h];
        item = null;
        why = DenyReason.None;
        point = default;
        int armed = Trackers[h].ArmedFriend;
        if (
            LastWalkFrame[h] < Time.frameCount - 1
            || armed < 0
            || armed != e.Id
            || !Loose(e.Item, Character.localCharacter)
        )
            return false;
        item = e.Item;
        why = e.Why;
        point = e.At;
        return true;
    }

    /// <summary>Self-test vr.602: how this hand's walk sees one item now (angle, eye gap, sight, verdict, offered) and
    /// the tracker's pick. Allocates: never on a hot path.</summary>
    internal static string Probe(bool left, Item item, VRRig rig)
    {
        int h = left ? 0 : 1;
        var aim = rig != null ? rig.Aim(left) : null;
        var c = Character.localCharacter;
        if (item == null || aim == null || Interaction.instance == null)
            return "no item, aim or Interaction";
        var eye = PhysicalInteraction.Eye(rig);
        var centre = item.Center();
        bool isHit = ReferenceEquals(item, LastOnRay[h]);
        float angle = PointPick.Angle(isHit, aim.position.N(), aim.forward.N(), centre.N());
        float raw = ReachOut.AimDegrees(
            aim.position.N(),
            (aim.position + aim.forward).N(),
            centre.N()
        );
        float eyeDistance = Judge(eye, item, centre, out _, out bool eyeSees);
        bool handSees = isHit || PhysicalInteraction.Visible(aim.position, centre, item);
        var why = PointPick.Verdict(eyeDistance, Reach(Interaction.instance), eyeSees);
        int id = item.photonView != null ? item.photonView.ViewID : -1;
        return FormattableString.Invariant(
            $"{item.name} view {id}: loose {Loose(item, c)}, near {Near.Contains(item)}, on ray {isHit}, angle {angle:0.0} (raw {raw:0.0}), eye {eyeDistance:0.00} m, eye sees {eyeSees}, hand sees {handSees}, verdict {why}, offered {PointPick.Offered(eyeSees, handSees)}; tracker pick {Trackers[h].Friend}, armed {Trackers[h].ArmedFriend}, ray hit {(LastOnRay[h] != null ? LastOnRay[h].name + " view " + LastOnRay[h].photonView.ViewID : "none")}"
        );
    }

    /// <summary>The same reach and sight verdict for one item now (Inject's re-check before the game takes it).</summary>
    internal static DenyReason Verdict(VRRig rig, Item item, out Vector3 point)
    {
        var centre = item.Center();
        point = centre;
        var interaction = Interaction.instance;
        if (interaction == null || rig == null)
            return DenyReason.None;
        float eyeDistance = Judge(
            PhysicalInteraction.Eye(rig),
            item,
            centre,
            out point,
            out bool eyeSees
        );
        return PointPick.Verdict(eyeDistance, Reach(interaction), eyeSees);
    }

    /// <summary>The eye's distance to the nearest point of the item's solid bounds (<paramref name="at"/>), and
    /// whether the eye sees any of its sight points (GrabSelector.SightPoints).</summary>
    private static float Judge(
        Vector3 eye,
        Item item,
        Vector3 centre,
        out Vector3 at,
        out bool eyeSees
    )
    {
        var bounds = PhysicalInteraction.SolidBounds(item, centre);
        at = bounds.ClosestPoint(eye);
        GrabSelector.SightPoints(at.N(), bounds.center.N(), bounds.extents.N(), Sight);
        eyeSees = false;
        for (int s = 0; s < GrabSelector.SightPointCount && !eyeSees; s++)
            eyeSees = PhysicalInteraction.Visible(eye, Sight[s].U(), item);
        return Vector3.Distance(eye, at);
    }

    /// <summary>A loose item a grip may take: live, interactible, not the held one, not a pack (#257), networked.</summary>
    private static bool Loose(Item item, Character c) =>
        item != null
        && c != null
        && item.gameObject.activeInHierarchy
        && item != c.data.currentItem
        && item is not Backpack
        && item.photonView != null
        && item.photonView.ViewID > 0
        && item.IsInteractible(c);

    private static void RefreshNear(Vector3 eye, float search)
    {
        float now = Time.unscaledTime;
        if (NearCache.Fresh(now, nearBuiltAt, NearSeconds, nearCentre.N(), eye.N(), NearMargin))
            return;
        Near.Clear();
        float near = search + NearMargin;
        foreach (var item in Item.ALL_ITEMS)
        {
            if (item != null && (item.transform.position - eye).sqrMagnitude <= near * near)
                Near.Add(item);
        }
        nearCentre = eye;
        nearBuiltAt = now;
    }
}
