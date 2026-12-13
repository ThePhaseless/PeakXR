using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.Sandbox;

/// <summary>The own hands reach the headset picture after a fall (#355). The arm steps read bones, which stayed right
/// while the eyes drew no arm at all.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The scout's skin colour on its body material (CharacterCustomization.cs:23, :280).</summary>
    static readonly int SkinColor = Shader.PropertyToID("_SkinColor");

    /// <summary>
    /// <c>vr.654-own-hands-drawn</c> (#355): a 1.5 s fall through the game's own RPC (<c>RPCA_Fall</c>, Character.cs:1792),
    /// then, up again with both hands held out level, each own hand must be in both eyes' pixels
    /// (<see cref="InEyePixels"/>) and the body mesh's bounds must hold both. Judged facing along a world axis: the
    /// renderer is culled by a world-aligned box, which is shallowest there. The mesh is hidden shadow-only, so the
    /// hands' shadow on the ground never counts as a hand.
    /// </summary>
    IEnumerator OwnHandsDrawnStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var driver = AvatarPoseDriver.Of(c);
        var skin = c.refs.mainRenderer;
        var parts = c.refs.ragdoll.partDict;
        if (driver == null || skin == null)
        {
            Fail("no pose driver or body mesh on the local character");
            yield break;
        }
        HeadFrame(out var head, out var forward, out var right);
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            Script(left).Position =
                head + (left ? -right : right) * 0.15f + Vector3.down * 0.25f + forward * 0.45f;
            Script(left).Rotation = HandLook(forward, Vector3.up);
        }
        c.photonView.RPC("RPCA_Fall", RpcTarget.All, 1.5f, 0f);
        yield return WaitFor(() => driver.ArmWeight <= 0f, 1f);
        if (driver.ArmWeight > 0f)
        {
            Fail(F($"the fall never took the arms (weight {driver.ArmWeight:0.00})"));
            yield break;
        }
        bool Up() =>
            driver.ArmWeight >= 1f
            && c.data.fullyConscious
            && c.data.isGrounded
            && OnOwnHead()
            && !AvatarPatches.BodyShowing(c.refs.hideTheBody);
        yield return WaitFor(Up, 8f);
        if (!Up())
        {
            Fail(
                F(
                    $"not back up 8 s after the fall (arm weight {driver.ArmWeight:0.00}, conscious {c.data.fullyConscious}, grounded {c.data.isGrounded}, own view {OnOwnHead()}, whole body shown {AvatarPatches.BodyShowing(c.refs.hideTheBody)})"
                )
            );
            yield break;
        }
        float yaw = rig.Head.eulerAngles.y;
        rig.RotateYaw(Mathf.DeltaAngle(yaw, Mathf.Round(yaw / 90f) * 90f));
        yield return Wait(1f);

        // What the cull read: names the cause when a proof below fails.
        var box = skin.bounds;
        var hip = parts[BodypartType.Hip].transform;
        var planes = GeometryUtility.CalculateFrustumPlanes(rig.HeadCamera);
        stepExtras.Add(
            F(
                $"body mesh: bounds {box.min} to {box.max}, in the eye's view {GeometryUtility.TestPlanesAABB(planes, box)}, live bounds {skin.updateWhenOffscreen}, on {skin.enabled && skin.gameObject.activeInHierarchy && !skin.forceRenderingOff}, {skin.shadowCastingMode}, layer {skin.gameObject.layer}, ghost {skin.sharedMaterial.GetFloat(VertexGhost):0.0}; hip {hip.position} turned {hip.eulerAngles}, eye {rig.Head.position} turned {rig.Head.eulerAngles}"
            )
        );
        // Every drawn bone of the hands lies in the mesh; the slack is for the frame the bounds may lag.
        box.Expand(0.1f);
        var hands = new[] { new List<Vector3>(), new List<Vector3>() };
        string outside = null;
        for (int i = 0; i < 2; i++)
        {
            string hand = i == 0 ? "left" : "right";
            var bone = parts[i == 0 ? BodypartType.Hand_L : BodypartType.Hand_R].transform;
            bool held = true;
            foreach (var t in bone.GetComponentsInChildren<Transform>())
            {
                var drawn = DrawnHands.DrawnBone(t);
                if (drawn == t)
                    continue;
                hands[i].Add(drawn.position);
                held &= box.Contains(drawn.position);
            }
            if (hands[i].Count < 2)
            {
                Fail($"the {hand} hand has no drawn bones to look for");
                yield break;
            }
            if (!held)
                outside = outside == null ? hand : "left and right";
        }
        // A dark skin on black sand at night differs by less than the pixels are judged at (b65, whose daily island had
        // it): magenta in the skin's own shader, which no ground comes near.
        var look = skin.material;
        var colour = look.GetColor(SkinColor);
        OnRestore(() => look.SetColor(SkinColor, colour));
        look.SetColor(SkinColor, Color.magenta);
        var shadow = skin.shadowCastingMode;
        for (int i = 0; i < 2 && stepOk; i++)
        {
            string hand = i == 0 ? "left" : "right";
            yield return Proved(
                InEyePixels(
                    $"own {hand} hand",
                    hands[i],
                    skin.name,
                    1f,
                    on => skin.shadowCastingMode = on ? shadow : ShadowCastingMode.ShadowsOnly,
                    $"vr-654-{hand}-hand-eye"
                )
            );
        }
        if (outside != null)
            Fail(
                $"the body mesh's bounds leave the {outside} hand out, so the eyes drop the arms once the body leaves the view"
            );
    }
}
