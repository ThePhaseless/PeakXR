using System.Collections;
using PeakXR.Core;
using UnityEngine;

namespace MpObserver;

/// <summary>
/// #363 on a modded B (<see cref="MpRequest.ArmEdge"/>): A, 3 m off, holds a hand straight up, past the top of the box the
/// game culls a scout's body by. B turns its look until that hand stands in its view and the game's box does not, the
/// place where the arm used to vanish, and counts the frames in which the box the mesh has now keeps it drawn. Both boxes
/// are tested as Unity culls: world bounds against the camera's planes. One picture of B's screen goes with it.
/// </summary>
internal sealed partial class Observer
{
    const string ArmEdgeStep = "vr.363-peer-arm-edge";

    /// <summary>Frames judged with the hand in view and the game's box out of it.</summary>
    const int ArmEdgeFrames = 30;

    static readonly Vector3[] boxCorners = new Vector3[8];

    IEnumerator ArmEdgeRequest(int id, double askedAt)
    {
        if (!modded)
        {
            Answer(id, MpRequest.ArmEdge, true, "vanilla B: no tracked arm to look at");
            yield break;
        }
        var a = FirstRemote();
        var local = Character.localCharacter;
        var cam = MainCamera.instance != null ? MainCamera.instance.GetComponent<Camera>() : null;
        // The body's box as the game ships it: A's own may be widened already.
        var prefab = Resources.Load<GameObject>("Character");
        var authored = prefab != null ? prefab.GetComponent<Character>().refs.mainRenderer : null;
        var skin = a != null ? a.refs.mainRenderer : null;
        if (local == null || cam == null || authored == null || skin == null)
        {
            Answer(
                id,
                MpRequest.ArmEdge,
                false,
                "no camera, character prefab or body mesh of A to look at"
            );
            yield break;
        }
        int staged = 0;
        int drawn = 0;
        var seen = Vector3.zero;
        for (float until = Now + 5f; Now < until && staged < ArmEdgeFrames; )
        {
            // After the frame is drawn: the camera, the bones and the box are the ones it was drawn with.
            yield return new WaitForEndOfFrame();
            if (a == null || skin == null || cam == null)
                break;
            var game = GeometryUtility.CalculateBounds(
                Corners(authored.localBounds),
                skin.rootBone.localToWorldMatrix
            );
            var parts = a.refs.ragdoll.partDict;
            var left = parts[BodypartType.Hand_L].transform.position;
            var right = parts[BodypartType.Hand_R].transform.position;
            // The palm: the hand bone is the wrist, and the arm stands straight up.
            var hand = (left.y > right.y ? left : right) + Vector3.up * 0.1f;
            if (AtEdge(cam.projectionMatrix * cam.worldToCameraMatrix, hand, game))
            {
                staged++;
                seen = cam.WorldToViewportPoint(hand);
                if (
                    GeometryUtility.TestPlanesAABB(
                        GeometryUtility.CalculateFrustumPlanes(cam),
                        skin.bounds
                    )
                )
                    drawn++;
            }
            else if (EdgePitch(cam, hand, game, out var look))
                local.data.lookValues = look;
        }
        if (staged > 0)
            yield return ShootA(
                checkpoints,
                ArmEdgeStep,
                "arm-edge",
                null,
                id,
                askedAt,
                turn: false
            );
        Write(
            new JsonLine()
                .Str("type", "arm-edge")
                .Num("t", Unix)
                .Num("staged", staged)
                .Num("drawn", drawn)
                .Vec("hand", seen.x, seen.y, seen.z)
        );
        Answer(
            id,
            MpRequest.ArmEdge,
            staged > 0,
            staged > 0
                ? "looked"
                : "no look of B had the raised hand in view and the game's box out of it"
        );
    }

    /// <summary>The hand is in the view and <paramref name="box"/> is not.</summary>
    static bool AtEdge(Matrix4x4 viewProjection, Vector3 hand, Bounds box)
    {
        var clip = viewProjection * new Vector4(hand.x, hand.y, hand.z, 1f);
        return clip.w > 0f
            && Mathf.Abs(clip.x) < 0.98f * clip.w
            && Mathf.Abs(clip.y) < 0.98f * clip.w
            && !GeometryUtility.TestPlanesAABB(
                GeometryUtility.CalculateFrustumPlanes(viewProjection),
                box
            );
    }

    /// <summary>A look (yaw, pitch up) from where the camera stands, toward the hand and tilted up until the box drops out
    /// of the view: the middle of the pitches that do it.</summary>
    static bool EdgePitch(Camera cam, Vector3 hand, Bounds box, out Vector2 look)
    {
        var at = cam.transform.position;
        float yaw = Mathf.Atan2(hand.x - at.x, hand.z - at.z) * Mathf.Rad2Deg;
        float from = float.NaN;
        float to = float.NaN;
        for (float pitch = -40f; pitch <= 80f; pitch += 0.25f)
        {
            // A camera looks down -Z.
            var view =
                Matrix4x4.Scale(new Vector3(1f, 1f, -1f))
                * Matrix4x4.TRS(at, Quaternion.Euler(-pitch, yaw, 0f), Vector3.one).inverse;
            if (AtEdge(cam.projectionMatrix * view, hand, box))
            {
                from = float.IsNaN(from) ? pitch : from;
                to = pitch;
            }
            else if (!float.IsNaN(to))
                break;
        }
        look = new Vector2(yaw, 0.5f * (from + to));
        return !float.IsNaN(from);
    }

    static Vector3[] Corners(Bounds box)
    {
        for (int i = 0; i < boxCorners.Length; i++)
            boxCorners[i] =
                box.center
                + Vector3.Scale(
                    box.extents,
                    new Vector3(
                        (i & 1) == 0 ? -1f : 1f,
                        (i & 2) == 0 ? -1f : 1f,
                        (i & 4) == 0 ? -1f : 1f
                    )
                );
        return boxCorners;
    }
}
