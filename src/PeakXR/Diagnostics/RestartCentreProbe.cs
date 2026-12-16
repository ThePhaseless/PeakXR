using System;
using System.Reflection;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Diagnostics;

// LAB ONLY (#404 F4): remove before merge. Brackets where in the frame the local torso leaves its physics body
// for the first frames after a VR start, so the one-frame centre jump at a restart can be placed in a phase.

/// <summary>Lab probe for #404 F4: the local torso's transform against its rigidbody, per frame phase, for the
/// first frames after <see cref="VRSession.Started"/>.</summary>
internal static class RestartCentreProbe
{
    private const int Frames = 10;
    private static int until = -1;

    internal static void Install()
    {
        VRSession.Started += () => until = Time.frameCount + Frames;
        var go = new GameObject("PeakXR_RestartCentreProbe");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.AddComponent<First>();
        go.AddComponent<Last>();
    }

    internal static void Log(string phase)
    {
        if (Time.frameCount > until)
            return;
        var c = Character.localCharacter;
        if (c == null || c.refs?.ragdoll == null)
            return;
        var parts = c.refs.ragdoll.partDict;
        if (
            !parts.TryGetValue(BodypartType.Torso, out var torso)
            || !parts.TryGetValue(BodypartType.Hip, out var hip)
        )
            return;
        var animator = c.refs.animator;
        var graph = animator != null ? animator.playableGraph : default;
        bool valid = graph.IsValid();
        var rigs = c.refs.ikRigBuilder;
        var rigGraph = rigs != null ? rigs.graph : default;
        Plugin.Log.LogInfo(
            FormattableString.Invariant(
                $"[lab] centre probe frame {Time.frameCount} {phase} fixed {Time.inFixedTimeStep} torso T {torso.transform.position:F2} R {torso.Rig.position:F2} off {Vector3.Distance(torso.transform.position, torso.Rig.position):0.00} hip T {hip.transform.position:F2} R {hip.Rig.position:F2} kin {torso.Rig.isKinematic} animator {(animator != null && animator.enabled)} graph {(valid ? $"{graph.IsPlaying()}/{graph.GetTimeUpdateMode()}" : "invalid")} rigs {(rigs != null && rigs.enabled)} rig-graph {(rigGraph.IsValid() ? $"{rigGraph.IsPlaying()}/{rigGraph.GetTimeUpdateMode()}" : "invalid")} warping {c.warping}"
            )
        );
    }

    [DefaultExecutionOrder(-32000)]
    private sealed class First : MonoBehaviour
    {
        private void FixedUpdate() => Log("fixed-first");

        private void Update() => Log("update-first");

        private void LateUpdate() => Log("late-first");
    }

    [DefaultExecutionOrder(32000)]
    private sealed class Last : MonoBehaviour
    {
        private void FixedUpdate() => Log("fixed-last");

        private void Update() => Log("update-last");

        private void LateUpdate() => Log("late-last");
    }

    /// <summary>CharacterRagdoll.FixedUpdate (CharacterRagdoll.cs:157-182): evaluates the animated pose into the
    /// part transforms, then writes the bodies' pose back (ResetTransform, :178-181).</summary>
    [HarmonyPatch]
    internal static class RagdollStep
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterRagdoll), "FixedUpdate");

        private static bool IsLocal(CharacterRagdoll r) =>
            Character.localCharacter != null && Character.localCharacter.refs.ragdoll == r;

        private static void Prefix(CharacterRagdoll __instance)
        {
            if (IsLocal(__instance))
                Log("ragdoll-before");
        }

        private static void Postfix(CharacterRagdoll __instance)
        {
            if (IsLocal(__instance))
                Log("ragdoll-after");
        }
    }
}
