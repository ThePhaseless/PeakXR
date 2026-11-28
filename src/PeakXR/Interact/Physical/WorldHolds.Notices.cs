using System.Reflection;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Interact.Physical;

/// <summary>
/// Scout cannon (WS-C1): from the light to the shot (<c>fireTime</c>, ScoutCannon.cs:170-182) a rising progress ramp
/// on the off hand of anyone within 4 m. The shot itself, a saved death at the checkpoint flag, the summit flare and
/// the summit countdown are the game's to tell (cue audit R53a): the mod adds nothing there.
/// </summary>
internal static partial class WorldHolds
{
    private const float CannonNear = 4f;

    internal static AccessTools.FieldRef<ScoutCannon, Transform> CannonEntry;

    private static ScoutCannon litCannon;
    private static float cannonLitAt;

    private static void TickCannon(Character c)
    {
        // A solo pause stops scaled time (PauseMenuHandler.cs:23): the fuse waits, silent, for the resume.
        if (!(Time.deltaTime > 0f) || litCannon == null)
            return;
        var entry = CannonEntry(litCannon);
        var at = entry != null ? entry.position : litCannon.transform.position;
        float t = Time.time - cannonLitAt;
        float fire = Mathf.Max(0.1f, litCannon.fireTime);
        if (t >= fire)
            litCannon = null;
        else if ((c.Center - at).sqrMagnitude < CannonNear * CannonNear)
            Affordance.Progress(VRInput.OffHandLeft, t / fire, hold: false);
    }

    /// <summary>ScoutCannon.RPCA_Light (ScoutCannon.cs:170, PunRPC on every client): the fuse caught; the shot
    /// follows after <c>fireTime</c>.</summary>
    [HarmonyPatch]
    internal static class CannonLit
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(ScoutCannon), "RPCA_Light");

        private static void Postfix(ScoutCannon __instance)
        {
            if (!VRSession.Active)
                return;
            litCannon = __instance;
            cannonLitAt = Time.time;
        }
    }
}
