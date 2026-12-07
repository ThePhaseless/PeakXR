using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// Thrown rows of <see cref="ItemHandUses"/> (#214): an item picked up from the ground by hand, swung and released
/// (<see cref="ThrowArc"/>, <see cref="SwingRelease"/>), then judged on what the thrown instance does. The throw
/// destroys the held object and instantiates a new world item (CharacterItems.cs:385-415), found by itemID since a
/// snapshot taken just before the swing. A throw that lands under <see cref="MinThrowDistance"/> is a setup failure,
/// not a broken mechanic.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Shortest fuse (s) left at the grab that still leaves time to stand, wind up and throw.</summary>
    const float ThrownMinFuse = 2.5f;

    /// <summary>
    /// One thrown row. The judge's fields are read from the database prefab: the thrown copy can be gone (exploded,
    /// broken, planted) before its judge runs. Dynamite.cs:56-117 (fuse, RPC_Explode), Frisbee.cs:40-49 (lift),
    /// MagicBean.cs:21-68 (planting), CloudFungus.cs:24-46 and Breakable.cs:61-124 (break and spawn).
    /// </summary>
    /// <summary>ThrowArc's extra rise (m) for a cloud fungus: about 21 degrees up instead of 9.</summary>
    const float FungusLift = 0.2f;

    IEnumerator ThrownUse(Item item)
    {
        var c = Character.localCharacter;
        var dynamite = item.GetComponentInChildren<Dynamite>(true);
        var frisbee = item.GetComponentInChildren<Frisbee>(true);
        string facing = FaceOpenThrow();
        yield return Wait(0.3f);

        // 1. On the ground 0.5 m ahead.
        var front = SandboxActions.FrontPoint(0.5f);
        var spot = Terrain(front + Vector3.up, Vector3.down, 3f, out var ground)
            ? ground.point + Vector3.up * 0.15f
            : front;
        if (!SandboxActions.SpawnItemAt(item, spot))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        var go = SandboxActions.LastSpawned;
        if (go != null)
            spawned.Add(go);
        var placed = go != null ? go.GetComponent<Item>() : null;
        if (placed == null)
        {
            Fail($"spawned {item.name} has no Item");
            yield break;
        }
        yield return Wait(0.6f);
        // Dynamite lights itself when the body is near where it appeared (TestLightWick, Dynamite.cs:111-117).
        if (dynamite != null)
        {
            yield return WaitFor(() => placed == null || ThrownLit(placed), 1f);
            if (placed == null || !ThrownLit(placed))
            {
                Fail(
                    F(
                        $"dynamite not lit 1 s after it was placed {Vector3.Distance(c.Center, spot):0.00} m from the body (lightFuseRadius {dynamite.lightFuseRadius:0.00} m)"
                    )
                );
                yield break;
            }
        }

        // 2. Picked up by the dominant hand; the hand that holds it throws it.
        yield return UseRowGrabFromGround(placed, DomLeft);
        if (!stepOk)
            yield break;
        // The holding hand is picked one Update after the equip (as GiveAndHold waits).
        yield return null;
        var held = HeldItem();
        ushort heldId = held.itemID;
        bool left = LocalHold.ItemInLeftHand;
        float fuseAtGrab = dynamite != null ? ThrownFuse(held, dynamite.startingFuseTime) : 0f;
        if (dynamite != null && fuseAtGrab < ThrownMinFuse)
        {
            Fail(F($"fuse too short for a hand throw: {fuseAtGrab:0.0} s"));
            yield break;
        }
        yield return StandUp(left);
        // A cloud fungus breaks only while it falls faster than 1 m/s after 0.5 s alive (CloudFungus.cs:24-36); a near
        // level 21 m/s hand throw lands about then (fix5 full run: landed, never broke). A thrown item falls at about
        // 23 m/s2 (flakes run 2: 8.1 to -5.3 m/s up in 0.57 s), so 9 degrees up lands near 0.54 s and 21 degrees near
        // 0.85 s, 0.35 s after it arms.
        ThrowArc(
            left,
            out var windup,
            out var release,
            item.GetComponentInChildren<CloudFungus>(true) != null ? FungusLift : 0f
        );
        yield return MoveTrack(left, windup, 0.4f);

        // A disc flies on its lift only when its up is near world up (Frisbee.cs:45-47): roll the hand until it is.
        float tilt = 0f;
        if (frisbee != null)
        {
            var disc = held != null ? held.GetComponentInChildren<Frisbee>() : null;
            for (int i = 0; disc != null; i++)
            {
                tilt = Vector3.Angle(disc.transform.up, Vector3.up);
                if (tilt <= 30f || i == 4)
                    break;
                var origin = VRRig.Instance.Origin.rotation;
                var level = Quaternion.FromToRotation(disc.transform.up, Vector3.up);
                HoldTurn(left, Quaternion.Inverse(origin) * level * origin * Script(left).Rotation);
                yield return Wait(0.15f);
            }
            if (disc == null || tilt > 30f)
            {
                SetupSkip(F($"the disc stayed {tilt:0} deg off level in the hand"));
                yield break;
            }
        }
        yield return Wait(0.3f);

        // 3. Snapshots right before the swing: neither the old ground object nor anything earlier counts.
        var roots = UseRowSnapshot();
        var vinesBefore = Ids<MagicBeanVine>();
        SnapshotItems();
        float fuse = dynamite != null ? ThrownFuse(HeldItem(), dynamite.startingFuseTime) : 0f;

        // 4-5. The swing, watching every frame for the thrown instance.
        Item thrown = null;
        var swing = SwingRelease(left, windup, release);
        bool swinging = true;
        float deadline = float.PositiveInfinity;
        while ((thrown = NewItem(heldId)) == null)
        {
            if (swinging && !(swinging = swing.MoveNext()))
                deadline = Now + 1f;
            if (Now > deadline)
                break;
            yield return null;
        }
        if (frisbee != null)
            FreeTurn(left);
        if (thrown == null)
        {
            var now = HeldItem();
            Fail(
                $"not thrown: no world item after the release (in hand {(now != null ? now.name : "nothing")}); {UseRowComponents(item)}"
            );
            yield break;
        }
        spawned.Add(thrown.gameObject);
        float releasedAt = Now;
        var releasePoint = thrown.Center();
        var thrownDisc = thrown.GetComponentInChildren<Frisbee>();
        float releaseTilt =
            thrownDisc != null ? Vector3.Angle(thrownDisc.transform.up, Vector3.up) : 0f;

        // Gone is destroyed (PhotonNetwork.Destroy) or deactivated (RPC_Explode, Dynamite.cs:107); the frame it goes
        // is the explosion frame.
        bool gone = false;
        float goneAt = 0f;
        bool inHandAtGone = false;
        bool Gone()
        {
            if (gone)
                return true;
            if (thrown != null && thrown.gameObject.activeInHierarchy)
                return false;
            gone = true;
            goneAt = Now;
            inHandAtGone = c.data.currentItem != null && c.data.currentItem.itemID == heldId;
            return true;
        }

        // #304: a cloud fungus that never broke. Its script switches itself off for good the first Update it sees a
        // state other than Ground or a remote owner (CloudFungus.cs:24-29); note when, and in what state.
        var thrownFungus = thrown.GetComponentInChildren<CloudFungus>(true);
        string fungusOff = "";
        void WatchFungus()
        {
            if (thrownFungus == null || thrownFungus.enabled || fungusOff.Length > 0)
                return;
            fungusOff = F(
                $"; fungus script off {Now - releasedAt:0.00} s after the release, state {thrown.itemState}, mine {thrown.photonView.IsMine}"
            );
        }

        // 6. Each physics frame until it lands or is gone.
        var tick = new WaitForFixedUpdate();
        float g = -Physics.gravity.y;
        float speed = 0f;
        float rise = 0f;
        float lastVy = 0f;
        float prevVy = float.NaN;
        float bestAccel = float.NegativeInfinity;
        int liftRun = 0;
        int liftBest = 0;
        var last = releasePoint;
        Vector3? landing = null;
        float landedAt = 0f;
        for (int n = 0; Now < releasedAt + 5f && !Gone(); n++)
        {
            WatchFungus();
            var at = thrown.Center();
            last = at;
            if (
                Now - releasedAt >= TouchdownFrom
                && Terrain(at, Vector3.down, TouchdownHeight, out var under)
            )
            {
                landing = under.point;
                landedAt = Now;
                break;
            }
            var rb = thrown.rig;
            if (rb != null)
            {
                float vy = rb.linearVelocity.y;
                if (n < 5 && rb.linearVelocity.magnitude > speed)
                {
                    speed = rb.linearVelocity.magnitude;
                    rise = Mathf.Asin(Mathf.Clamp(vy / speed, -1f, 1f)) * Mathf.Rad2Deg;
                }
                lastVy = vy;
                // Frisbee lift: vertical acceleration above -0.8 g while aloft; a run of frames, so a single
                // collision's halved velocity (Frisbee.cs:53) does not count.
                if (!float.IsNaN(prevVy) && !Terrain(at, Vector3.down, TouchdownHeight, out _))
                {
                    float accel = (vy - prevVy) / Time.fixedDeltaTime;
                    bestAccel = Mathf.Max(bestAccel, accel);
                    liftRun = accel > -0.8f * g ? liftRun + 1 : 0;
                    liftBest = Mathf.Max(liftBest, liftRun);
                }
                prevVy = vy;
            }
            yield return tick;
        }
        var landPoint = landing ?? last;
        if (landing == null)
            landedAt = Now;

        // 7. A short hand throw is not read as a broken mechanic.
        float distance = FlatDistance(releasePoint, landPoint);
        string note = F(
            $"{facing}; release {speed:0.0} m/s, {rise:0} deg up, landed {distance:0.0} m from the release {(gone ? goneAt : landedAt) - releasedAt:0.00} s after it at {lastVy:0.0} m/s up{(landing == null ? (gone ? " (gone in the air)" : " (no touchdown seen)") : "")}; {UseRowComponents(item)}"
        );
        if (distance < MinThrowDistance)
        {
            SetupSkip(F($"thrown {distance:0.0} m: {note}"));
            yield break;
        }

        if (dynamite != null)
        {
            while (!Gone() && Now < releasedAt + fuse + 2f)
                yield return null;
            if (!gone)
            {
                Fail(
                    F(
                        $"dynamite still there {Now - releasedAt:0.0} s after the release (fuse {fuse:0.0} s): {note}"
                    )
                );
                yield break;
            }
            float after = goneAt - releasedAt;
            GameObject blast = null;
            for (float end = Now + 0.5f; blast == null && Now < end; )
            {
                blast = UseRowFreshNamed(roots, dynamite.explosionPrefab.name);
                if (blast == null)
                    yield return null;
            }
            float blastFrom =
                blast != null ? Vector3.Distance(blast.transform.position, c.Center) : 0f;
            string seen = F(
                $"lit before the grab, fuse {fuseAtGrab:0.0} s at the grab and {fuse:0.0} s at the release, gone {after:0.0} s after the release, blast {(blast != null ? F($"{blastFrom:0.0} m") : "not seen")} from the body, in hand at the blast {inHandAtGone}"
            );
            if (after < fuse - 0.5f || after > fuse + 2f)
                Fail($"exploded off its fuse: {seen}: {note}");
            else if (blast == null)
                Fail($"no fresh {dynamite.explosionPrefab.name}: {seen}: {note}");
            else if (blastFrom < MinThrowDistance)
                Fail($"blast within {MinThrowDistance} m of the thrower: {seen}: {note}");
            else if (inHandAtGone)
                Fail($"exploded in hand: {seen}: {note}");
            else
                stepNote = seen + "; " + note;
            yield break;
        }

        if (item.GetComponentInChildren<Snowball>(true) != null)
        {
            stepNote = note;
            yield break;
        }

        if (frisbee != null)
        {
            string lift = F(
                $"longest lift run {liftBest} physics frames over -0.8 g (best {(float.IsNegativeInfinity(bestAccel) ? 0f : bestAccel / g):0.00} g), disc {releaseTilt:0} deg off level at the release (in hand {tilt:0})"
            );
            if (liftBest >= 3)
                stepNote = lift + "; " + note;
            else
                Fail($"no frisbee lift: {lift}: {note}");
            yield break;
        }

        var bean = item.GetComponentInChildren<MagicBean>(true);
        if (bean != null)
        {
            // A bean planted on a slope or face has no terrain right under it; it stops where it hit
            // (MagicBean.cs:62-66), and the vine check decides.
            var planted = landing ?? last;
            MagicBeanVine vine = null;
            while (
                (vine = Fresh<MagicBeanVine>(vinesBefore)) == null
                && Now < landedAt + bean.timeToPlant + 3f
            )
                yield return null;
            if (vine == null)
            {
                Fail(
                    F(
                        $"no vine {bean.timeToPlant + 3f:0.0} s after the landing (timeToPlant {bean.timeToPlant:0.0} s): {note}"
                    )
                );
                yield break;
            }
            var view = vine.GetComponentInParent<Photon.Pun.PhotonView>();
            spawned.Add(view != null ? view.gameObject : vine.gameObject);
            float off = Vector3.Distance(vine.transform.position, planted);
            if (off > 3f)
                Fail(F($"vine grew {off:0.0} m from the landing: {note}"));
            else
                stepNote =
                    F($"vine {Now - landedAt:0.0} s after the landing, {off:0.0} m from it; ")
                    + note;
            yield break;
        }

        // Breakers: the thrown copy goes, and what it breaks into appears (named after its prefab plus "(Clone)").
        var names = new List<string>();
        List<string> alternate = null;
        var fungus = item.GetComponentInChildren<CloudFungus>(true);
        var breakable = item.GetComponentInChildren<Breakable>(true);
        if (fungus != null)
            names.Add(fungus.instantiateOnBreak.name);
        else if (breakable != null && breakable.breakOnCollision)
        {
            foreach (var p in breakable.instantiateOnBreak)
                names.Add(p.name);
            // Break swaps in the alternate list by chance (Breakable.cs:92-96); the non-item spawns come either way
            // (RPC_BroadcastBreak, :128-138).
            if (breakable.alternateChance > 0f)
            {
                alternate = new List<string>();
                foreach (var p in breakable.alternateInstantiateOnBreak)
                    alternate.Add(p.name);
            }
            foreach (var p in breakable.instantiateNonItemOnBreak)
            {
                names.Add(p.name);
                alternate?.Add(p.name);
            }
        }
        else if (
            item.GetComponentInChildren<ShelfShroom>(true) is { breakOnCollision: true } shelf
            && shelf.instantiateOnBreak != null
        )
            names.Add(shelf.instantiateOnBreak.name);
        else
        {
            Fail("no thrown judge for this item: " + note);
            yield break;
        }
        // Gone alone proves nothing: a break must leave something to see.
        if (names.Count == 0)
        {
            Fail("no thrown judge: the item breaks into nothing listed: " + note);
            yield break;
        }
        bool found = false;
        for (float end = Now + 3f; !found && Now < end; )
        {
            WatchFungus();
            found =
                Gone()
                && (
                    ThrownAllFresh(roots, names)
                    || (alternate != null && ThrownAllFresh(roots, alternate))
                );
            if (!found)
                yield return null;
        }
        string speeds =
            breakable != null && fungus == null
                ? F(
                    $", release {speed:0.0} m/s against minBreakVelocity {breakable.minBreakVelocity:0.0}"
                )
                : "";
        if (!gone)
            Fail(
                $"not broken 3 s after it came down{speeds}{FungusState(thrown, fungusOff)}: {note}"
            );
        else if (!found)
            Fail($"broke but no fresh {string.Join(", ", names)}{speeds}: {note}");
        else
            stepNote =
                F(
                    $"broke {goneAt - releasedAt:0.0} s after the release into {string.Join(", ", names)}; "
                ) + note;
    }

    /// <summary>#304's reading of a thrown cloud fungus that did not break: whether its script still runs, how long it
    /// counted itself alive (the count stops when the script switches off) and the state its break check reads.</summary>
    static string FungusState(Item thrown, string fungusOff)
    {
        var f = thrown != null ? thrown.GetComponentInChildren<CloudFungus>(true) : null;
        if (f == null)
            return "";
        float alive = GameMember.Field<CloudFungus, float>("timeAlive")(f);
        bool broke = GameMember.Field<CloudFungus, bool>("alreadyBroke")(f);
        return F(
                $"; fungus enabled {f.enabled}, timeAlive {alive:0.00} s, alreadyBroke {broke}, state {thrown.itemState}, mine {thrown.photonView.IsMine}, kinematic {thrown.rig.isKinematic}, vy {thrown.rig.linearVelocity.y:0.0}"
            ) + fungusOff;
    }

    /// <summary>Whether a fresh root appeared for every name.</summary>
    bool ThrownAllFresh(HashSet<int> roots, List<string> names)
    {
        foreach (var n in names)
        {
            if (UseRowFreshNamed(roots, n) == null)
                return false;
        }
        return true;
    }

    /// <summary>The dynamite's lit flag (DataEntryKey.FlareActive, Dynamite.cs:58, :142).</summary>
    static bool ThrownLit(Item item) =>
        item.data != null
        && item.data.TryGetDataEntry<BoolItemData>(DataEntryKey.FlareActive, out var lit)
        && lit.Value;

    /// <summary>The fuse left (s): DataEntryKey.Fuel, which starts at startingFuseTime (Dynamite.cs:53, :119-125).</summary>
    static float ThrownFuse(Item item, float starting) =>
        item != null
        && item.data != null
        && item.data.TryGetDataEntry<FloatItemData>(DataEntryKey.Fuel, out var fuel)
            ? fuel.Value
            : starting;
}
