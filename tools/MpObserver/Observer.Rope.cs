using System;
using System.Collections;
using PeakXR.Core;
using Photon.Pun;
using UnityEngine;
using Zorro.Core;

namespace MpObserver;

/// <summary>
/// #453 (<see cref="MpRequest.HangRope"/>): B shoots a rope at A's point, as A's own HangRope does
/// (RopeAnchorProjectile.GetShot, RopeAnchorWithRope.SpawnRope, RopeShooter.cs:104). The anchor's owner spawns the rope
/// (RopeAnchorWithRope.cs:28-32), so B owns both on either host, and A reads only the remote segments. B answers after
/// the spool-out with the rope's view id and its simulation segment count, for A to set beside its own count.
/// </summary>
internal sealed partial class Observer
{
    GameObject hungAnchor;
    GameObject hungRope;

    IEnumerator HangRopeRequest(int id, string line)
    {
        if (
            !MpRequest.TryReadPoint(line, out double x, out double y, out double z)
            || !MpRequest.TryReadDirection(line, out double dx, out double dz)
        )
        {
            Answer(id, MpRequest.HangRope, false, "no point or direction for the rope");
            yield break;
        }
        RopeShooter shooter = null;
        foreach (var item in SingletonAsset<ItemDatabase>.Instance.Objects)
        {
            var s = item != null ? item.GetComponentInChildren<RopeShooter>(true) : null;
            if (s != null && s.ropeAnchorWithRopePref != null)
            {
                shooter = s;
                break;
            }
        }
        if (shooter == null)
        {
            Answer(id, MpRequest.HangRope, false, "no RopeShooter item with a rope anchor prefab");
            yield break;
        }
        RemoveHungRope();
        var top = new Vector3((float)x, (float)y, (float)z);
        var dir = new Vector3((float)dx, 0f, (float)dz);
        hungAnchor = PhotonNetwork.Instantiate(
            shooter.ropeAnchorWithRopePref.name,
            top,
            Quaternion.identity,
            0
        );
        hungAnchor
            .GetComponent<RopeAnchorProjectile>()
            .photonView.RPC("GetShot", RpcTarget.AllBuffered, top, 0.05f, shooter.length, -dir);
        var anchor = hungAnchor.GetComponent<RopeAnchorWithRope>();
        for (float until = Now + 3f; Now < until && anchor.rope == null; )
            yield return null;
        if (anchor.rope == null)
        {
            Answer(id, MpRequest.HangRope, false, "the anchor spawned no rope");
            yield break;
        }
        hungRope = anchor.ropeInstance;
        for (float until = Now + anchor.spoolOutTime + 1.5f; Now < until; )
            yield return null;
        var rope = anchor.rope;
        Answer(
            id,
            MpRequest.HangRope,
            true,
            FormattableString.Invariant(
                $"rope view {rope.photonView.ViewID} at {V(top)}, {rope.SegmentCount} simulation segments, climbable {rope.isClimbable}, master {PhotonNetwork.IsMasterClient}"
            )
        );
    }

    void RemoveHungRope()
    {
        // The rope first: the anchor's destroy would leave it attached to nothing.
        foreach (var go in new[] { hungRope, hungAnchor })
            if (go != null && go.GetComponent<PhotonView>() is { IsMine: true })
                PhotonNetwork.Destroy(go);
        hungRope = null;
        hungAnchor = null;
    }
}
