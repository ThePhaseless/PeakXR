using System.Collections;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.UI.Common;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>How much open space (m) vr.222b faces before opening the menu: past its 4.2 world units and the panel's
    /// half width.</summary>
    const float MenuFarClear = 5f;

    /// <summary>
    /// vr.222b (#410): at <c>Camera.WorldScale</c> 0.6 Manual and <c>UI.MenuDistance</c> 2.5 the pause menu opens
    /// 2.5 real m = 4.2 world units from the head, past the old fixed 4 m re-spawn radius, so PlaceMenu re-spawned it
    /// every frame (WorldCanvases.PlaceMenu: the radius is now <c>MenuDistanceWorld</c> + 2.2 real m). With
    /// <c>UI.MenuFollow</c> Fixed, so only that branch can move it, the scripted head moves 0.1 m and turns 10 degrees
    /// for 1 s: the menu's eye point (<c>TrackedCanvas.Eye</c>, set only by the open branch) and content centre
    /// (<c>Position</c>) must not change. The settings come back in <c>finally</c>, a timeout too.
    /// </summary>
    IEnumerator MenuFarScaleStep()
    {
        var rig = VRRig.Instance;
        var gui = GUIManager.instance;
        var c = Character.localCharacter;
        var cfg = UIWorldFeature.Settings;
        if (rig == null || gui == null || c == null || cfg == null)
        {
            Fail("setup: no rig, GUIManager, character or ui.world settings");
            yield break;
        }
        var mode = CameraFeature.WorldScaleModeEntry;
        var scale = CameraFeature.WorldScaleEntry;
        var modeWas = mode.Value;
        float scaleWas = scale.Value;
        float distanceWas = cfg.MenuDistance.Value;
        var followWas = cfg.MenuFollow.Value;
        float tiltWas = cfg.MenuTilt.Value;
        float widthWas = cfg.MenuWidth.Value;
        var before = VRInput.TestOverride;
        System.Action apply = null;
        try
        {
            scale.Value = WorldScale.Min;
            mode.Value = WorldScaleMode.Manual;
            cfg.MenuDistance.Value = 2.5f;
            cfg.MenuFollow.Value = MenuFollowMode.Fixed;
            // Level with the eye and as narrow as allowed: 4.2 world units out, a menu 8 deg under the eye reached the
            // ground at its bottom edge on level beach and came in to 2.76 (rel runs). Neither moves the re-spawn radius.
            cfg.MenuTilt.Value = 0f;
            cfg.MenuWidth.Value = 0.8f;
            float want = 1f / WorldScale.Min;
            yield return WaitFor(
                () => Mathf.Abs(rig.Scale - want) <= 0.002f && FadeView.Alpha < FadedAbove,
                4f
            );
            yield return Wait(0.5f);
            if (Mathf.Abs(rig.Scale - want) > 0.002f)
            {
                Fail(F($"setup: rig scale {rig.Scale:0.000}, not {want:0.000} (world scale 0.6)"));
                yield break;
            }
            // Toward open, level ground: a wall, the floor or a prop ahead pulls the menu in, short of the old radius the
            // step needs it past.
            if (
                !ClearHeading(
                    c,
                    rig,
                    out float turn,
                    out string obstacle,
                    MenuFarClear,
                    levelFor: 4f
                )
            )
            {
                Fail(
                    F(
                        $"setup: no {MenuFarClear:0} m of open space in any heading for the menu: {obstacle}"
                    )
                );
                yield break;
            }
            rig.RotateYaw(turn);
            yield return Wait(0.5f);
            c.input.pauseWasPressed = true;
            gui.UpdatePaused();
            yield return Until(() => GUIManager.InPauseMenu, 5f, "pause menu did not open");
            if (!stepOk)
                yield break;
            var t = TrackedOf(RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>()));
            yield return WaitFor(() => t != null && t.WasOpen && t.Settled && !t.Retest, 3f);
            if (t == null || !t.WasOpen)
            {
                Fail("setup: the pause menu is not a placed world menu");
                yield break;
            }
            var head = rig.Head;
            float away = Vector3.Distance(t.Position, head.position);
            // The old radius was 4 world units: nearer than that, the step cannot tell the fix from the bug.
            if (!(away > 4f))
            {
                Fail(
                    F(
                        $"setup: the menu opened {away:0.00} world units from the head (wall scale {t.Scale:0.00}), not past 4: nothing to prove"
                    )
                );
                yield break;
            }
            var eye = t.Eye;
            var at = t.Position;
            var fromPos = VRInput.HeadPosition;
            var fromRot = VRInput.HeadRotation;
            var right = fromRot * Vector3.right;
            float k = 0f;
            apply = () =>
            {
                before?.Invoke();
                VRInput.HeadPosition = fromPos + right * (0.1f * k);
                VRInput.HeadRotation = Quaternion.Euler(0f, 10f * k, 0f) * fromRot;
            };
            VRInput.TestOverride = apply;
            int respawns = 0;
            float drift = 0f,
                start = Now;
            var lastEye = eye;
            while (Now - start < 1f)
            {
                k = Mathf.SmoothStep(0f, 1f, (Now - start) / 0.5f);
                yield return null;
                if ((t.Eye - lastEye).sqrMagnitude > 1e-8f)
                    respawns++;
                lastEye = t.Eye;
                drift = Mathf.Max(drift, Vector3.Distance(t.Position, at));
            }
            var note = F(
                $"rig x{rig.Scale:0.000}, menu {away:0.00} world units from the head (re-spawn radius {cfg.MenuDistanceWorld + RealScale.World(2.2f):0.00}); head moved {Vector3.Distance(VRInput.HeadPosition, fromPos) * rig.Scale:0.00} world units and turned 10 deg: eye point re-set on {respawns} frames, centre moved {drift:0.000} at most"
            );
            if (respawns > 0 || drift > 0.02f)
                Fail("the far menu re-spawned while the head moved: " + note);
            else
                Note(note);
        }
        finally
        {
            if (apply != null && VRInput.TestOverride == apply)
                VRInput.TestOverride = before;
            cfg.MenuFollow.Value = followWas;
            cfg.MenuTilt.Value = tiltWas;
            cfg.MenuWidth.Value = widthWas;
            cfg.MenuDistance.Value = distanceWas;
            mode.Value = modeWas;
            scale.Value = scaleWas;
        }
    }
}
