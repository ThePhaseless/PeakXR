using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Locomotion;
using PeakXR.Render;
using PeakXR.UI.Common;
using PeakXR.UI.Status;
using PeakXR.UI.World;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.247-own-head-mirror</c>: the own head is hidden only from the eyes (<see cref="OwnHead"/>). A probe camera
/// 1.5 m in front of the face, rendered once the way a mirror or the photobooth renders (Mirror.cs:7,
/// AirportPhotoboothKiosk.cs:111), must draw every active hidden head renderer whose state reaches its render
/// (<see cref="DrawnHeadsFor"/>), the eye camera must draw none of them, and none may be drawn once the probe's render
/// ends. That count read 54 of 54 while the witness showed only the head ball, so the probe also proves it in pixels:
/// once the body settles, with time held still and the ghost hands hidden, hiding the face cards and hats for one frame
/// must change the head mesh's padded rect by more than the frame before changed it, however the face reaches the
/// camera. With a strong tint forced on the status rim (#174), the comfort vignette forced closed and the fade forced to
/// half (#204), the probe must never draw any of them, the eye must draw each in every frame, and clearing them must not
/// change the probe image beyond what the frame before changed. Every drawn renderer under the rig head must carry
/// <see cref="EyeOnly"/>.
/// <c>vr.274-own-head-hidden</c>: no own head, face or hat renderer drawn by the eye camera in any frame of a sprint,
/// jumps, a wall climb and a ragdoll fall; in VR and in flat play.
/// </summary>
internal sealed partial class SelfTestRunner
{
    IEnumerator OwnHeadCheck()
    {
        var fails = new List<string>();
        var notes = new List<string>();
        // vr.33's ragdoll leaves the body falling and the arms raised: let it settle with time running first, before
        // the hidden heads and the rig are read (#184).
        var me = Character.localCharacter;
        if (me != null)
        {
            yield return WaitFor(() => me.data.fullyConscious && me.data.isGrounded, 2f);
            if (!(me.data.fullyConscious && me.data.isGrounded))
                notes.Add("body not settled in 2 s");
            yield return Wait(0.5f);
        }
        var rig = VRRig.Instance;
        if (OwnHead.Hidden.Count == 0)
        {
            bool expected =
                string.Equals(
                    AvatarConfig.Instance.OwnBody,
                    AvatarConfig.ShowArms,
                    StringComparison.Ordinal
                ) && Rig.RigDriver.ViewOnBody;
            if (expected)
                Fail("own head not hidden from the eyes in OwnBody Arms with the view on the body");
            else
                stepNote = "own head not hidden (OwnBody or view): nothing to judge";
            yield break;
        }
        var head = OwnHead.Hidden[0];
        if (rig == null || rig.HeadCamera == null || head == null)
        {
            Fail("no head camera or head renderer");
            yield break;
        }

        int probeDrawn = -1;
        int probeTotal = -1;
        int eyeDrawn = -1;
        var go = new GameObject("PeakXR.SelfTest.HeadProbe");
        var probe = go.AddComponent<Camera>();
        probe.enabled = false;
        probe.stereoTargetEye = StereoTargetEyeMask.None;
        var texture = new RenderTexture(ProbeSize, ProbeSize, 24);
        probe.targetTexture = texture;
        var face = head.bounds.center;
        var forward = Vector3.ProjectOnPlane(rig.HeadCamera.transform.forward, Vector3.up);
        if (forward.sqrMagnitude < 1e-4f)
            forward = Vector3.forward;
        go.transform.position = face + forward.normalized * 1.5f * rig.Scale;
        go.transform.LookAt(face);

        // The face cards and hats: the head mesh is left out, so the A/B shows what the ball alone cannot.
        var hide =
            Character.localCharacter != null ? Character.localCharacter.refs.hideTheBody : null;
        var headMesh = hide != null ? hide.headRend : null;
        var parts = new List<Renderer>();
        foreach (var r in OwnHead.Hidden)
            if (r != null && r.enabled && r.gameObject.activeInHierarchy && r != headMesh)
                parts.Add(r);

        // #174: a status tint on the rim while the probe reads; only the eye may draw it. StatusRuntime's own guard.
        string noRim =
            !UIWorldRuntime.Ready ? "UIWorldRuntime.Ready is false"
            : UIStatusFeature.Intensity == null ? "ui.status is not running"
            : UIWorldFeature.Settings?.StatusOverlays.Value != StatusOverlayMode.Peripheral
                ? "UI.StatusOverlays is not Peripheral"
            : StatusRuntime.RimRenderer == null ? "no rim built yet"
            : null;
        var rimRenderer = noRim == null ? StatusRuntime.RimRenderer : null;
        // #204: the rim, the closed vignette and the half fade, each counted per camera while forced on.
        var overlays = new List<ForcedOverlay>(3);
        ForcedOverlay fade = null;
        float veilSignal = -1f;
        float veilNoise = -1f;

        Action<ScriptableRenderContext, Camera> record = (_, cam) =>
        {
            if (cam == probe)
            {
                if (probeDrawn < 0)
                    probeDrawn = DrawnHeadsFor(probe, out probeTotal);
                for (int i = 0; i < overlays.Count; i++)
                {
                    var o = overlays[i];
                    if (!o.On)
                        continue;
                    o.ProbeRenders++;
                    o.ProbeHits += OverlayDrawnFor(o.R, cam);
                }
            }
            else if (cam == rig.HeadCamera)
            {
                eyeDrawn = DrawnHeads();
                for (int i = 0; i < overlays.Count; i++)
                {
                    var o = overlays[i];
                    if (!o.On)
                        continue;
                    o.EyeFrames++;
                    o.EyeHits += OverlayDrawnFor(o.R, cam);
                }
            }
        };
        int count = OwnHead.Hidden.Count;
        float timeScale = Time.timeScale;
        try
        {
            if (rimRenderer != null)
                StatusRuntime.TestTint = RimTestTint;
            LocomotionDriver.TestIntensity = 1f;
            // Update and LateUpdate have shown both once this yield returns, whichever frame phase the step resumes in.
            yield return null;
            if (rimRenderer != null)
                overlays.Add(
                    new ForcedOverlay
                    {
                        Label = "status rim",
                        R = rimRenderer,
                        On = true,
                    }
                );
            var vignette = Vignette();
            var vignetteRenderer = vignette != null ? vignette.GetComponent<Renderer>() : null;
            if (vignetteRenderer != null)
                overlays.Add(
                    new ForcedOverlay
                    {
                        Label = "comfort vignette",
                        R = vignetteRenderer,
                        On = true,
                    }
                );
            else
                fails.Add(
                    "comfort vignette forced on but no PeakXR.ComfortVignette under the rig head"
                );
            if (UIWorldRuntime.Ready)
            {
                var sphere = rig.Head.Find(FadeName);
                var sphereRenderer = sphere != null ? sphere.GetComponent<Renderer>() : null;
                if (sphereRenderer != null)
                {
                    // Turned on in the pixel phase: the veil shots wait for a clear view.
                    fade = new ForcedOverlay { Label = "fade sphere", R = sphereRenderer };
                    overlays.Add(fade);
                }
                else
                    fails.Add("fade sphere: no PeakXR_Fade under the rig head");
            }
            else
                notes.Add("no fade sphere to judge (UIWorldRuntime.Ready is false)");
            // After the forcing frame: every gate is hooked by now, so this reads the state EyeOnly set for each camera.
            RenderPipelineManager.beginCameraRendering += record;
            JudgeRigHead(rig, fails, notes);

            probe.Render();
            int after = DrawnHeads();
            notes.Add(
                F(
                    $"probe drew {probeDrawn} of {probeTotal} active head renderers ({count} hidden), {after} after its render"
                )
            );
            if (probeTotal <= 0)
                fails.Add("no active head renderer for the probe to draw");
            else if (probeDrawn != probeTotal)
                fails.Add(
                    F(
                        $"a mirror-like camera drew {probeDrawn} of the {probeTotal} active head renderers, want all"
                    )
                );
            if (after != 0)
                fails.Add(
                    F($"{after} head renderers left drawn after the probe render, want none")
                );

            // The head ball's bounds: the hats' skinned AABBs spread the parts' rect over the whole image
            // (256x256 in every logged run).
            var rect = PartsRect(probe, new List<Renderer> { headMesh != null ? headMesh : head });
            if (parts.Count == 0)
                fails.Add("no active face or hat renderer for the probe to prove");
            else if (rect.width * rect.height < 64)
                fails.Add(
                    F($"the head projects to only {rect.width * rect.height} px in the probe")
                );
            else
            {
                // Time held still (vr.173's pattern) and the ghost hands hidden: in full runs a frame changed
                // 11-33 % of the image (vr.33 leaves the body settling, ghost hands over the face), filtered runs
                // 2-3 % (#184).
                Time.timeScale = 0f;
                ReachGhost.HiddenForTest = true;
                yield return null;
                probe.Render();
                var before = ReadRect(texture, rect);
                // The drawer sees each switch at the next frame's start, so a frame passes before each read;
                // the noise spans one frame like the signal.
                yield return null;
                probe.Render();
                var shown = ReadRect(texture, rect);
                SetEnabled(parts, false);
                yield return null;
                probe.Render();
                var off = ReadRect(texture, rect);
                SetEnabled(parts, true);
                float noise = DrawnPixels.ChangedShare(before, shown);
                float signal = DrawnPixels.ChangedShare(shown, off);
                notes.Add(
                    F(
                        $"hiding the face and hats changed {signal:P1} of the head's {rect.width}x{rect.height} px area, the frame before {noise:P1} (time held)"
                    )
                );
                if (signal - noise < HeadPixelShare)
                    fails.Add(
                        F(
                            $"the mirror-like camera does not draw the face or hat: hiding them changed {signal:P1} of the head's area against {noise:P1} in the frame before"
                        )
                    );
            }

            // Held here too, for when the face check stopped short of its reads.
            Time.timeScale = 0f;
            if (overlays.Count > 0)
            {
                yield return null;
                probe.Render();
                ProbeShot(texture, probe, "veil");
                yield return ShotNow("veil");
                yield return Witness("veil");
                if (fade != null)
                {
                    VRFade.Set(this, OverlayFade);
                    FadeView.Snap(OverlayFade);
                    // The sphere's LateUpdate turns its renderer on for this alpha.
                    yield return null;
                    fade.On = true;
                }
                var whole = new RectInt(0, 0, ProbeSize, ProbeSize);
                yield return null;
                probe.Render();
                var onA = ReadRect(texture, whole);
                yield return null;
                probe.Render();
                var onB = ReadRect(texture, whole);
                StatusRuntime.TestTint = Color.clear;
                LocomotionDriver.TestIntensity = 0f;
                VRFade.Clear(this);
                FadeView.Snap(VRFade.Target);
                foreach (var o in overlays)
                    o.On = false;
                yield return null;
                probe.Render();
                var cleared = ReadRect(texture, whole);
                veilNoise = DrawnPixels.ChangedShare(onA, onB);
                veilSignal = DrawnPixels.ChangedShare(onB, cleared);
            }
            yield return WaitFor(() => eyeDrawn >= 0, 2f);
        }
        finally
        {
            // In the finally so a cut-off step stops counting too.
            RenderPipelineManager.beginCameraRendering -= record;
            // The game never touches enabled on these (HideTheBody.Toggle sets the ghost and shadow casters only).
            SetEnabled(parts, true);
            Time.timeScale = timeScale;
            ReachGhost.HiddenForTest = false;
            StatusRuntime.TestTint = null;
            LocomotionDriver.TestIntensity = null;
            VRFade.Clear(this);
            UnityEngine.Object.Destroy(go);
            texture.Release();
            UnityEngine.Object.Destroy(texture);
        }
        notes.Add(F($"eye drew {eyeDrawn} of {count} head renderers ({head.name} first)"));
        if (eyeDrawn != 0)
            fails.Add(F($"the eye camera drew {eyeDrawn} head renderers, want none"));
        if (rimRenderer == null)
            notes.Add($"no status rim to judge ({noRim})");
        foreach (var o in overlays)
        {
            notes.Add(
                F(
                    $"{o.Label} forced on: probe drew it in {o.ProbeHits} of {o.ProbeRenders} renders, eye in {o.EyeHits} of {o.EyeFrames} frames"
                )
            );
            if (o.ProbeHits != 0)
                fails.Add(
                    F(
                        $"a mirror-like camera drew the {o.Label} in {o.ProbeHits} of {o.ProbeRenders} renders, want none"
                    )
                );
            if (o.EyeFrames == 0 || o.EyeHits != o.EyeFrames)
                fails.Add(
                    F(
                        $"the eye camera drew the {o.Label} in {o.EyeHits} of {o.EyeFrames} frames while forced on, want all"
                    )
                );
        }
        if (veilSignal >= 0f)
        {
            notes.Add(
                F(
                    $"clearing the forced overlays changed {veilSignal:P1} of the probe image, the frame before {veilNoise:P1}"
                )
            );
            if (veilSignal - veilNoise >= HeadPixelShare)
                fails.Add(
                    F(
                        $"clearing the forced overlays changed {veilSignal:P1} of the probe image against {veilNoise:P1} in the frame before: a mirror-like camera draws one"
                    )
                );
        }
        Conclude(fails, notes);
    }

    /// <summary>Every drawn renderer under the rig head must carry a live <see cref="EyeOnly"/> gate, or a mirror draws
    /// it round the player's head (#204). The head camera's own children, when it is not under the rig head, are only
    /// noted: they may be the game's.</summary>
    static void JudgeRigHead(VRRig rig, List<string> fails, List<string> notes)
    {
        // Read a frame after the step's null check: the rig may have lost its head or camera since.
        if (rig.Head == null)
        {
            notes.Add("no rig head to check its renderers");
            return;
        }
        var renderers = new List<Renderer>();
        rig.Head.GetComponentsInChildren(false, renderers);
        var open = Ungated(renderers, out int on);
        if (open.Count == 0)
            notes.Add(F($"rig head renderers on: {on}, all eye-only"));
        else
            fails.Add("rig head renderers drawn for every camera: " + string.Join(", ", open));
        var hc = rig.HeadCamera;
        if (hc == null)
        {
            notes.Add("no head camera to check its children");
            return;
        }
        var cam = hc.transform;
        if (cam.IsChildOf(rig.Head))
            return;
        cam.GetComponentsInChildren(false, renderers);
        open = Ungated(renderers, out _);
        if (open.Count > 0)
            notes.Add("head camera children not eye-only: " + string.Join(", ", open));
    }

    /// <summary>Names of the enabled renderers in <paramref name="renderers"/> without a live gate; <paramref name="on"/>
    /// counts the enabled ones.</summary>
    static List<string> Ungated(List<Renderer> renderers, out int on)
    {
        var open = new List<string>();
        on = 0;
        foreach (var r in renderers)
        {
            if (!r.enabled)
                continue;
            on++;
            if (!(r.TryGetComponent<EyeOnly>(out var g) && g.isActiveAndEnabled))
                open.Add(r.name);
        }
        return open;
    }

    /// <summary>vr.247's forced head-locked overlay, counted per camera while <see cref="On"/>.</summary>
    sealed class ForcedOverlay
    {
        public string Label;
        public Renderer R;
        public bool On;
        public int ProbeRenders;
        public int ProbeHits;
        public int EyeFrames;
        public int EyeHits;
    }

    /// <summary>The rig-head fade sphere's name (<see cref="FadeSphere.Attach"/>).</summary>
    const string FadeName = "PeakXR_Fade";

    // Half black: a full fade to black is a fade other code waits for, and this step's fade is not one, as in vr.480
    const float OverlayFade = 0.5f;

    /// <summary>vr.247's probe texture side in pixels: the face and hats span about 40-60 px at 1.5 m.</summary>
    const int ProbeSize = 256;

    /// <summary>vr.247's forced rim tint: a strong red, far off sand, sea and sky.</summary>
    static readonly Color RimTestTint = new(1f, 0.1f, 0.1f, 0.8f);

    /// <summary>1 when a forced overlay reaches <paramref name="cam"/>'s render: on, active, on a layer it renders and not
    /// switched off for it. A renderer the resident drawer may hold counts as reaching every camera, since the drawer
    /// keeps one state a frame. Allocation-free; runs inside beginCameraRendering.</summary>
    static int OverlayDrawnFor(Renderer r, Camera cam) =>
        r != null
        && r.enabled
        && r.gameObject.activeInHierarchy
        && (cam.cullingMask & (1 << r.gameObject.layer)) != 0
        && (!r.forceRenderingOff || ResidentDrawer.Allowed(r) != false)
            ? 1
            : 0;

    /// <summary>The probe's last render as shot <paramref name="tag"/>, view <c>probe</c>: what a mirror sees.</summary>
    void ProbeShot(RenderTexture rt, Camera cam, string tag)
    {
        if (!EnsureShots())
            return;
        var (index, step) = ShotStep();
        var meta = ShotWriter.Meta(index, step, tag, "probe");
        AddFrameState(meta);
        var error = shots.FromTexture(
            rt,
            false,
            ShotFile(index, step, tag, "probe"),
            index,
            meta.Raw("cam", ShotWriter.Cam(cam))
        );
        if (error != null)
            ShotProblem(true, $"probe {tag}: {error}");
    }

    /// <summary>The face cards and hats fill much of the head ball's padded rect, so hiding them changes far more than
    /// 2 % beyond what a frame of held time changes.</summary>
    const float HeadPixelShare = 0.02f;

    static void SetEnabled(List<Renderer> renderers, bool on)
    {
        foreach (var r in renderers)
            if (r != null)
                r.enabled = on;
    }

    /// <summary>The probe-texture rect that holds every renderer in <paramref name="parts"/>, padded by 25 % a side
    /// (which also covers a ReadPixels origin mismatch), clamped to the texture.</summary>
    static RectInt PartsRect(Camera cam, List<Renderer> parts)
    {
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var r in parts)
        {
            var b = r.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? b.min.x : b.max.x,
                    (i & 2) == 0 ? b.min.y : b.max.y,
                    (i & 4) == 0 ? b.min.z : b.max.z
                );
                Vector2 v = cam.WorldToViewportPoint(corner);
                min = Vector2.Min(min, v);
                max = Vector2.Max(max, v);
            }
        }
        if (parts.Count == 0)
            return default;
        var pad = (max - min) * 0.25f;
        min = Vector2.Max(Vector2.zero, min - pad);
        max = Vector2.Min(Vector2.one, max + pad);
        int x = Mathf.FloorToInt(min.x * ProbeSize);
        int y = Mathf.FloorToInt(min.y * ProbeSize);
        return new RectInt(
            x,
            y,
            Mathf.Max(0, Mathf.CeilToInt(max.x * ProbeSize) - x),
            Mathf.Max(0, Mathf.CeilToInt(max.y * ProbeSize) - y)
        );
    }

    /// <summary>The RGBA8 pixels of <paramref name="r"/> in <paramref name="rt"/>; its source rect is read
    /// bottom-left first, like viewport coordinates. Six times per vr.247, never per frame.</summary>
    static byte[] ReadRect(RenderTexture rt, RectInt r)
    {
        var was = RenderTexture.active;
        var tex = new Texture2D(r.width, r.height, TextureFormat.RGBA32, false);
        try
        {
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(r.x, r.y, r.width, r.height), 0, 0, false);
            return tex.GetRawTextureData<byte>().ToArray();
        }
        finally
        {
            RenderTexture.active = was;
            UnityEngine.Object.Destroy(tex);
        }
    }

    /// <summary>
    /// The renderers of <see cref="OwnHead.Hidden"/> that a non-eye camera (mirror, photobooth, witness) gets, of the
    /// active ones (<paramref name="total"/>): on, in <paramref name="cam"/>'s culling mask, and given back by
    /// <see cref="OwnHead"/> for it. A MeshRenderer the GPU Resident Drawer holds keeps the eye's state in every
    /// camera, so it counts only when opted out (a missing getter counts as not reaching). This is render state:
    /// after the opt-out it reads N/N, a cheap signal and not proof that the face shows (vr.247's pixel A/B is).
    /// Allocation-free; runs inside beginCameraRendering.
    /// </summary>
    static int DrawnHeadsFor(Camera cam, out int total)
    {
        int n = 0;
        total = 0;
        var hidden = OwnHead.Hidden;
        for (int i = 0; i < hidden.Count; i++)
        {
            var r = hidden[i];
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy)
                continue;
            total++;
            if (
                OwnHead.Drawn(r)
                && (cam.cullingMask & (1 << r.gameObject.layer)) != 0
                && (r is not MeshRenderer || ResidentDrawer.Allowed(r) == false)
            )
                n++;
        }
        return n;
    }

    static int DrawnHeads()
    {
        int n = 0;
        foreach (var r in OwnHead.Hidden)
            if (r != null && OwnHead.Drawn(r))
                n++;
        return n;
    }

    static readonly int VertexGhost = Shader.PropertyToID("_VertexGhost");

    /// <summary>Seconds each vr.274 motion runs.</summary>
    const float HeadPhaseSeconds = 1.5f;

    /// <summary>
    /// <c>vr.274-own-head-hidden</c>: the own head (HideTheBody.headRend, HideTheBody.cs:10), face (:14) and hats
    /// (CustomizationRefs.playerHats) must never be drawn by the eye camera while the view is on the own head, through
    /// a sprint, two jumps, a wall climb (the sandbox's test wall offline) and a 1.5 s ragdoll fall (RPCA_Fall,
    /// Character.cs:1792), which the view watches from the own eyes unless Camera.DetachOnRagdoll is on. Each eye render is
    /// judged after <see cref="OwnHead"/> set its state: a renderer counts as
    /// drawn when it is on, not shadow-only or switched off, in the view, and neither hidden by the W/Character
    /// shader's ghost (<c>_VertexGhost</c> 1, every part within <see cref="Core.BodyGhost.Radius"/> flat) nor, for a
    /// face card the ghost does not reach (GD/Face Cards), seen from behind. In flat play (-peakxr-novr) the head must
    /// be the game's own: PeakXR holds none of it hidden, and in every frame each renderer keeps the game's hiding
    /// (<see cref="NotGameHidden"/>). The motions are the game's input (stick, sprint, jump), the
    /// climb its own start (CharacterClimbing.TryToStartWallClimb, CharacterClimbing.cs:549).
    /// </summary>
    IEnumerator OwnHeadHiddenStep()
    {
        var c = Character.localCharacter;
        var hide = c != null ? c.refs.hideTheBody : null;
        if (hide == null)
        {
            Fail("no HideTheBody on the local character");
            yield break;
        }
        var heads = new List<Renderer> { hide.headRend };
        if (hide.face != null)
            heads.AddRange(hide.face.GetComponentsInChildren<Renderer>(true));
        if (hide.refs != null && hide.refs.playerHats != null)
            heads.AddRange(hide.refs.playerHats);
        var home = c.Center;
        var drawn = new Dictionary<string, int>(StringComparer.Ordinal);
        var phaseFrames = new Dictionary<string, int>(StringComparer.Ordinal);
        string phase = "stand";
        var planes = new Plane[6];
        var materials = new List<Material>();
        // Flat: each renderer's state as the game left it, which must hold in every frame.
        var gameState = new List<(ShadowCastingMode shadow, bool off)>(heads.Count);
        foreach (var r in heads)
            gameState.Add(r != null ? (r.shadowCastingMode, r.forceRenderingOff) : default);
        bool flat = !VRSession.Active;
        float until = Now + 40f;
        Action<ScriptableRenderContext, Camera> check = null;
        check = (_, cam) =>
        {
            // Removes itself: a dropped step never runs a finally block.
            if (Now > until)
            {
                RenderPipelineManager.beginCameraRendering -= check;
                return;
            }
            // The game shows the body itself while passed out or dead (HideTheBody.cs:41).
            if (!EyeCamera(cam) || !OnOwnHead() || AvatarPatches.BodyShowing(hide))
                return;
            phaseFrames[phase] = phaseFrames.TryGetValue(phase, out int f) ? f + 1 : 1;
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            var at = cam.transform.position;
            var centre = hide.headRend != null ? hide.headRend.bounds.center : c.Head;
            for (int i = 0; i < heads.Count; i++)
            {
                var r = heads[i];
                if (
                    flat
                        ? !NotGameHidden(r, gameState[i], materials)
                        : !DrawnToEye(r, cam, at, centre, planes, materials)
                )
                    continue;
                string key = phase + ": " + r.name;
                drawn[key] = drawn.TryGetValue(key, out int n) ? n + 1 : 1;
            }
        };
        RenderPipelineManager.beginCameraRendering += check;
        try
        {
            yield return Wait(0.5f);
            phase = "sprint";
            SelfTestInputPatch.SprintUntil = Now + HeadPhaseSeconds;
            yield return Wait(HeadPhaseSeconds + 0.3f);
            phase = "jump";
            for (int i = 0; i < 2; i++)
            {
                SelfTestInputPatch.JumpOnce = true;
                yield return Wait(0.9f);
            }
            phase = "climb";
            yield return HeadClimb(c);
            phase = "ragdoll";
            c.photonView.RPC("RPCA_Fall", RpcTarget.All, HeadPhaseSeconds, 0f);
            yield return Wait(HeadPhaseSeconds);
            yield return WaitFor(() => c.data.fullyConscious && c.data.isGrounded, 5f);
            phase = "after";
            yield return Wait(0.3f);
        }
        finally
        {
            RenderPipelineManager.beginCameraRendering -= check;
            SelfTestInputPatch.SprintUntil = 0f;
        }
        SandboxActions.Warp(c, home);
        yield return WaitFor(() => !c.warping, 3f);

        var fails = new List<string>();
        string verdict = flat ? "not as the game hid it" : "drawn by the eye camera";
        foreach (var kv in drawn)
            fails.Add(F($"{kv.Key} {verdict} in {kv.Value} frames"));
        if (!VRSession.Active && OwnHead.Hidden.Count > 0)
            fails.Add(
                F(
                    $"flat play with {OwnHead.Hidden.Count} head renderers hidden by PeakXR, want the game's own"
                )
            );
        // With Camera.DetachOnRagdoll on (off by default) the tumble takes the view off the head, so only the motions on
        // foot must show.
        foreach (var p in new[] { "sprint", "jump" })
            if (!phaseFrames.ContainsKey(p))
                fails.Add(p + ": no eye frame judged");
        var note = new List<string>
        {
            (VRSession.Active ? "VR" : "flat") + F($", {heads.Count} head renderers"),
        };
        foreach (var kv in phaseFrames)
            note.Add(F($"{kv.Key} {kv.Value} frames"));
        if (climbNote != null)
            note.Add(climbNote);
        if (fails.Count > 0)
            Fail(string.Join("; ", fails) + " | " + string.Join(", ", note));
        else
            stepNote = string.Join(", ", note);
    }

    string climbNote;

    /// <summary>The test wall (or a map wall) faced from 0.6 m and the game's own climb start toward it; when it fails,
    /// <see cref="climbNote"/> says why, else it is null and the body is on the wall.</summary>
    IEnumerator StartClimb(Character c)
    {
        climbNote = null;
        if (PhysicalInteraction.StartWallClimb == null || !FindWall(c, out var wall, out var stand))
        {
            climbNote = "climb skipped: no wall or no climb start";
            yield break;
        }
        SandboxActions.Warp(c, CentreOver(c, stand));
        yield return Wait(0.5f);
        yield return WaitFor(() => !c.warping, 3f);
        yield return Wait(1f);
        var toWall = -Flat(wall.normal);
        float yaw = Mathf.Atan2(toWall.x, toWall.z) * Mathf.Rad2Deg;
        var rig = VRRig.Instance;
        if (VRSession.Active && rig != null)
            rig.RotateYaw(Mathf.DeltaAngle(rig.Head.eulerAngles.y, yaw));
        else
            c.data.lookValues = new Vector2(yaw, 0f);
        yield return Wait(0.6f);
        PhysicalInteraction.StartWallClimb(c.refs.climbing, true, toWall, false, 1.25f);
        yield return WaitFor(() => c.data.isClimbing, 1f);
        if (!c.data.isClimbing)
        {
            climbNote = "climb skipped: the climb did not start";
        }
    }

    /// <summary>vr.274's climb: <see cref="StartClimb"/>, the stick up for <see cref="HeadPhaseSeconds"/>, then let go.
    /// A missing wall leaves a note, not a failure.</summary>
    IEnumerator HeadClimb(Character c)
    {
        yield return StartClimb(c);
        if (climbNote != null)
            yield break;
        SelfTestInputPatch.SprintUntil = Now + HeadPhaseSeconds;
        yield return Wait(HeadPhaseSeconds);
        SelfTestInputPatch.SprintUntil = 0f;
        c.refs.climbing.StopAnyClimbing();
        yield return WaitFor(() => c.data.isGrounded, 3f);
        climbNote = "climbed";
    }

    /// <summary>The camera that shows the player the world: the rig's eye in VR, the game's main camera flat.</summary>
    static bool EyeCamera(Camera cam)
    {
        if (cam == null || cam.cameraType != CameraType.Game)
            return false;
        if (VRSession.Active)
            return OwnHead.IsEye(cam);
        return MainCamera.instance != null && cam.gameObject == MainCamera.instance.gameObject;
    }

    /// <summary>The view is in the own head and not black: a chase or spectate view shows the head on purpose.</summary>
    static bool OnOwnHead() =>
        !VRSession.Active
        || (
            Rig.RigDriver.ViewOnBody
            && !Rig.RigDriver.ViewDetached
            && UI.Common.FadeView.Alpha < 0.99f
        );

    /// <summary>
    /// Flat vr.274: whether <paramref name="r"/> left the game's first-person hiding: its shadow mode or render switch
    /// changed from <paramref name="game"/>, or a material with <c>_VertexGhost</c> lost the 1 that
    /// HideTheBody.Toggle(false) writes (HideTheBody.cs:57-104). Flat play judges no bounds: a renderer's world AABB is
    /// far looser than its mesh (KnightHelmet's corner reaches 1 m flat from its centre at a diagonal heading), so it
    /// named heads the shader's ghost hides.
    /// </summary>
    static bool NotGameHidden(
        Renderer r,
        (ShadowCastingMode shadow, bool off) game,
        List<Material> materials
    )
    {
        if (r == null)
            return false;
        if (r.shadowCastingMode != game.shadow || r.forceRenderingOff != game.off)
            return true;
        r.GetSharedMaterials(materials);
        foreach (var m in materials)
            if (m != null && m.HasProperty(VertexGhost) && m.GetFloat(VertexGhost) < 0.99f)
                return true;
        return false;
    }

    /// <summary>Whether <paramref name="r"/> shows in <paramref name="cam"/>'s image (see vr.274).</summary>
    static bool DrawnToEye(
        Renderer r,
        Camera cam,
        Vector3 at,
        Vector3 headCentre,
        Plane[] planes,
        List<Material> materials
    )
    {
        if (
            r == null
            || !r.enabled
            || !r.gameObject.activeInHierarchy
            || !OwnHead.Drawn(r)
            || (cam.cullingMask & (1 << r.gameObject.layer)) == 0
        )
            return false;
        var b = r.bounds;
        if (!GeometryUtility.TestPlanesAABB(planes, b))
            return false;
        r.GetSharedMaterials(materials);
        bool ghosted = materials.Count > 0;
        foreach (var m in materials)
            ghosted &= m != null && m.HasProperty(VertexGhost) && m.GetFloat(VertexGhost) >= 0.99f;
        if (ghosted)
        {
            // Every corner within the ghost's flat radius: the shader dithers it all out.
            float far = 0f;
            for (int i = 0; i < 4; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? b.min.x : b.max.x,
                    at.y,
                    (i & 2) == 0 ? b.min.z : b.max.z
                );
                far = Mathf.Max(far, Vector3.Distance(corner, at));
            }
            return far >= Core.BodyGhost.Radius;
        }
        // A face card faces out of the head; from inside or behind the head only its culled back shows.
        return Vector3.Dot(b.center - headCentre, at - b.center) > 0f;
    }
}
