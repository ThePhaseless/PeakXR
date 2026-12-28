using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Controllers;
using PeakXR.VR;
using PeakXR.XR;
using PeakXR.XRInput;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.Sandbox;

/// <summary>
/// The controllers at a menu as the player sees them: from the OpenXR runtime where it offers its models, lit by the
/// scene, in its shadows, with the print on their buttons, and gone with <c>UI.ControllerModel</c> off.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.137b: at the title both models come from the runtime when it offers any (its own answer, so PeakXR's feature
    /// for them cannot fail behind the stand-ins), every resting part is drawn with URP/Lit, and the eyes' pixels show
    /// the sun's light and shadows on the right one and the print on its Primary button. Then the setting hides both
    /// models and brings the same ones back.
    /// </summary>
    IEnumerator ControllerLookCheck()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip = "hold mode: the hands are a person's";
            yield break;
        }
        if (ControllerGhosts.Instance == null)
        {
            stepSkip = "ui.controllers not active";
            yield break;
        }
        yield return TitleMenuUp();
        if (!stepOk || stepSkip != null)
            yield break;
        // Scripted input brings no device, and the models load from the device names.
        if (
            XRInputSampler.ControllerName(true) == null
            || XRInputSampler.ControllerName(false) == null
        )
        {
            SetupSkip("no controller device on one of the hands to show a model of");
            yield break;
        }
        var setting = ControllerGhostFeature.Enabled;
        bool was = setting.Value;
        BeginHands();
        try
        {
            setting.Value = true;
            HeadFrame(out var head, out var forward, out var right);
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                Script(left).Position =
                    head + (left ? -right : right) * 0.15f + Vector3.down * 0.25f + forward * 0.45f;
                Script(left).Rotation = HandLook(forward, Vector3.up);
            }
            yield return ModelsFromSource();
            if (stepOk)
                yield return ShotAt(
                    "vr-137b-pads",
                    (VRRig.Instance.LeftHand.position + VRRig.Instance.RightHand.position) * 0.5f
                );
            if (stepOk)
                yield return LookInTheSun();
            if (stepOk)
                yield return ModelsFollowSetting();
        }
        finally
        {
            setting.Value = was;
            EndHands();
        }
    }

    /// <summary>The key and root of the model that shows on the hand, fully faded in; false with none.</summary>
    static bool ModelShows(bool left, out string key, out Transform root) =>
        ControllerGhosts.TryState(left, out key, out float alpha, out root)
        && alpha >= 1f
        && root != null
        && root.gameObject.activeSelf;

    /// <summary>The drawn parts of a controller model, without its dots.</summary>
    static List<MeshRenderer> ModelParts(Transform root)
    {
        var parts = new List<MeshRenderer>();
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
            // The name ControllerGhosts gives a part's mesh. The runtime switches a hidden node's renderer off.
            if (
                r.enabled
                && r.GetComponent<MeshFilter>()
                    .sharedMesh.name.StartsWith("PeakXR_ControllerGhost ", StringComparison.Ordinal)
            )
                parts.Add(r);
        return parts;
    }

    /// <summary>Both models show, the runtime's own where it offers them, and every part is lit and casts
    /// shadows.</summary>
    IEnumerator ModelsFromSource()
    {
        bool offered = XRRuntimeInfo.RenderModels;
        bool Up(bool left) =>
            ModelShows(left, out var key, out _)
            && (!offered || key.StartsWith("runtime/", StringComparison.Ordinal));
        yield return WaitFor(() => Up(true) && Up(false), 5f);
        if (!offered)
            stepExtras.Add("the runtime offers no render models: the stand-ins are judged");
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            string hand = left ? "left" : "right";
            bool up = Up(left);
            bool shows = ModelShows(left, out var key, out var root);
            if (!up)
            {
                Fail(
                    shows
                        ? $"the runtime offers its controller models, but the {hand} hand still shows {key} after 5 s"
                        : $"the title shows no controller model in the {hand} hand after 5 s (loaded {key ?? "none"})"
                );
                yield break;
            }
            for (var c = GhostControl.Body; c <= GhostControl.Bumper; c++)
                if (
                    ControllerGhosts.TryPart(left, c, out _, out _, out var look)
                    && look != GhostLook.Rest
                )
                {
                    Fail($"setup: the {hand} {c} is not at rest but in its {look} colour");
                    yield break;
                }
            var parts = ModelParts(root);
            if (parts.Count == 0)
            {
                Fail($"the {hand} model {key} draws no part");
                yield break;
            }
            foreach (var part in parts)
            {
                var shader = part.sharedMaterial.shader;
                if (
                    shader.name == "Universal Render Pipeline/Lit"
                    && shader.isSupported
                    && part.shadowCastingMode == ShadowCastingMode.On
                )
                    continue;
                Fail(
                    $"the {hand} model's {part.name} is not lit: shader {shader.name}, supported {shader.isSupported}, shadows {part.shadowCastingMode}"
                );
                yield break;
            }
            stepExtras.Add($"{hand} hand: {key}, {parts.Count} parts drawn");
        }
    }

    /// <summary>
    /// The right model's light, shadows and print, with the title's sun turned to shine over the player's left shoulder:
    /// where it stands it may light only the far side. The eye then sees faces at 0.7 of the sun's full strength. The
    /// sun is the same in both of a proof's pictures, so turning it proves nothing by itself. It goes back at the end.
    /// Where the scenery shades that shoulder, take the other one (<c>-right</c>).
    /// </summary>
    IEnumerator LookInTheSun()
    {
        var sun = RenderSettings.sun;
        if (sun == null)
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional && l.isActiveAndEnabled)
                    sun = l;
        if (sun == null || sun.shadows == LightShadows.None)
        {
            Fail(
                sun == null
                    ? "setup: the title has no sun"
                    : "setup: the title's sun casts no shadows"
            );
            yield break;
        }
        HeadFrame(out _, out var forward, out var right);
        var light = (forward * 0.7f + right * 0.4f + Vector3.down * 0.6f).normalized;
        var toWorld = Quaternion.LookRotation(
            VRRig.Instance.Origin.TransformDirection(light),
            Vector3.up
        );
        var was = sun.transform.rotation;
        try
        {
            sun.transform.rotation = toWorld;
            yield return Wait(0.1f);
            if (Vector3.Angle(sun.transform.forward, toWorld * Vector3.forward) > 1f)
            {
                Fail("setup: something else turns the title's sun");
                yield break;
            }
            yield return LightOnGrey(sun, light, forward, right);
            if (stepOk)
                yield return PrintOnPrimary(forward);
        }
        finally
        {
            if (sun != null)
                sun.transform.rotation = was;
        }
        // In the title's own sun; the hand is still at the eyes.
        if (
            stepOk
            && ModelShows(false, out var key, out _)
            && key.StartsWith("runtime/", StringComparison.Ordinal)
            && ControllerGhosts.TryPart(false, GhostControl.Primary, out _, out var at, out _)
        )
            yield return ShotAt("vr-137b-letter", at.GetComponent<MeshRenderer>().bounds.center);
    }

    /// <summary>
    /// The sun lights the right model, a shade on its way darkens the model, and the model darkens a plate behind it.
    /// Its parts are plain mid-grey meanwhile, in their own material, layer and shadow settings: a proof counts a pixel
    /// only from a step of 40 of 255 (<see cref="DrawnPixels"/>), and a Steam Frame's plastic (14 to 19 of 255) goes from
    /// about 11 in shade to 42 at most in full sun, mid-grey from about 92 to 195.
    /// </summary>
    /// <param name="sun">The sun, whose shadows go hard for the last proof.</param>
    /// <param name="light">The way the sun shines, in tracking space as the other two.</param>
    /// <param name="forward">The head's level forward.</param>
    /// <param name="right">The head's level right.</param>
    IEnumerator LightOnGrey(Light sun, Vector3 light, Vector3 forward, Vector3 right)
    {
        ModelShows(false, out _, out var root);
        // Everything below hangs under it in tracking space, so the world scale changes nothing.
        var origin = VRRig.Instance.Origin;
        var parts = ModelParts(root);
        var plastic = new Color(0.5f, 0.5f, 0.5f);
        var grey = new MaterialPropertyBlock();
        grey.SetTexture("_BaseMap", Texture2D.whiteTexture);
        grey.SetColor("_BaseColor", plastic);
        var prop = RoomProps.Lit(plastic);
        // In the middle of the tonemapper's curve: at 0.15 and at 0.5 the same shadow is a step of only 25 to 30 of 255.
        var slate = RoomProps.Lit(new Color(0.28f, 0.28f, 0.28f));
        MeshRenderer shade = null,
            plate = null;
        var softness = sun.shadows;
        try
        {
            foreach (var part in parts)
                part.SetPropertyBlock(grey);
            yield return Wait(0.1f);
            var box = parts[0].bounds;
            var body = parts[0];
            foreach (var part in parts)
            {
                box.Encapsulate(part.bounds);
                if (part.bounds.size.sqrMagnitude > body.bounds.size.sqrMagnitude)
                    body = part;
            }

            // The sun is on rendering layer 1: on 2 it misses the model and nothing else changes.
            uint layers = body.renderingLayerMask;
            yield return Proved(
                InEyePixels(
                    "sunlight on the controller",
                    BoxCorners(box.center, box.extents),
                    body.name,
                    1f,
                    on =>
                    {
                        foreach (var part in parts)
                            if (part != null)
                                part.renderingLayerMask = on ? layers : 2u;
                    },
                    "vr-137b-sunlight-eye"
                )
            );
            if (!stepOk)
                yield break;

            var pad = origin.InverseTransformPoint(box.center);
            shade = RoomProps.Box(
                origin,
                "PeakXR_PadShade",
                pad - light * 0.5f,
                new Vector3(0.3f, 0.3f, 0.02f),
                prop
            );
            shade.transform.localRotation = Quaternion.LookRotation(light, Vector3.up);
            shade.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            yield return Proved(
                InEyePixels(
                    "shadow on the controller",
                    BoxCorners(body.bounds.center, body.bounds.extents * 0.6f),
                    shade.name,
                    1f,
                    on => shade.enabled = on,
                    "vr-137b-shadow-on-eye",
                    darkens: true
                )
            );
            if (!stepOk)
                yield break;
            shade.enabled = false;

            // The filter of a soft shadow is about as wide as a slim handle, whose shadow then never gets dark enough.
            sun.shadows = LightShadows.Hard;
            // Where the shadow of the model's middle falls 0.25 m behind it, beside the model as the eye sees it.
            var spot = pad + light * (0.25f / Vector3.Dot(light, forward));
            plate = RoomProps.Box(
                origin,
                "PeakXR_PadPlate",
                spot + forward * 0.01f,
                new Vector3(0.5f, 0.5f, 0.02f),
                slate
            );
            plate.transform.localRotation = Quaternion.LookRotation(forward, Vector3.up);
            var round = new List<Vector3>(4);
            for (int k = 0; k < 4; k++)
                round.Add(
                    origin.TransformPoint(
                        spot
                            + right * ((k & 1) == 0 ? -0.1f : 0.1f)
                            + Vector3.up * (k < 2 ? -0.1f : 0.1f)
                    )
                );
            yield return Proved(
                InEyePixels(
                    "shadow of the controller",
                    round,
                    body.name,
                    1f,
                    on =>
                    {
                        foreach (var part in parts)
                            if (part != null)
                                part.shadowCastingMode = on
                                    ? ShadowCastingMode.On
                                    : ShadowCastingMode.Off;
                    },
                    "vr-137b-shadow-of-eye",
                    darkens: true
                )
            );
        }
        finally
        {
            if (sun != null)
                sun.shadows = softness;
            foreach (var part in parts)
                if (part != null)
                    part.SetPropertyBlock(null);
            if (shade != null)
                Destroy(shade.gameObject);
            if (plate != null)
                Destroy(plate.gameObject);
            Destroy(prop);
            Destroy(slate);
        }
    }

    static List<Vector3> BoxCorners(Vector3 centre, Vector3 extents)
    {
        var corners = new List<Vector3>(8);
        for (int k = 0; k < 8; k++)
            corners.Add(
                centre
                    + Vector3.Scale(
                        extents,
                        new Vector3(k & 1, (k >> 1) & 1, k >> 2) * 2f - Vector3.one
                    )
            );
        return corners;
    }

    /// <summary>
    /// The print on the right Primary button, from the runtime's own texture, 0.22 m from the eyes. Hidden, the whole
    /// button takes the colour of one texel at its rim, and the pixels are read in a box as tight as the button, so only
    /// print on that button can change them: it fills 6 to 14 % of such a box on a Steam Frame's and an Index's. The hand
    /// stays there for the picture.
    /// </summary>
    IEnumerator PrintOnPrimary(Vector3 forward)
    {
        ModelShows(false, out var key, out _);
        // The shipped models have no texture.
        if (!key.StartsWith("runtime/", StringComparison.Ordinal))
            yield break;
        if (!ControllerGhosts.TryPart(false, GhostControl.Primary, out _, out var at, out _))
        {
            stepExtras.Add("this controller has no lower button: no print judged");
            yield break;
        }
        var mesh = at.GetComponent<MeshFilter>().sharedMesh;
        var vertices = mesh.vertices;
        var normals = mesh.normals;
        var uvs = mesh.uv;
        var triangles = mesh.triangles;
        var facing = Vector3.zero;
        float whole = 0f;
        for (int t = 0; t < triangles.Length; t += 3)
        {
            int a = triangles[t],
                b = triangles[t + 1],
                c = triangles[t + 2];
            float area = Vector3
                .Cross(vertices[b] - vertices[a], vertices[c] - vertices[a])
                .magnitude;
            facing += (normals[a] + normals[b] + normals[c]) * area;
            whole += 3f * area;
        }
        // A button closed on every side has no mean direction.
        if (uvs.Length == 0 || facing.magnitude < 0.05f * whole)
        {
            Fail(
                uvs.Length == 0
                    ? "the runtime's Primary button has no texture coordinates"
                    : "setup: the Primary button's mesh does not say which way it faces"
            );
            yield break;
        }

        var origin = VRRig.Instance.Origin;
        HeadFrame(out var head, out _, out _);
        var goal = head + forward * 0.22f;
        Vector3 Facing() => origin.InverseTransformDirection(at.TransformDirection(facing));
        Vector3 Place() => origin.InverseTransformPoint(at.TransformPoint(mesh.bounds.center));
        // Fingers up and the thumb's side to the eyes, so the letter stands upright; then the rest of the way as measured.
        Script(false).Rotation = HandLook(Vector3.up, -forward);
        for (int i = 0; i < 3; i++)
        {
            yield return Wait(0.1f);
            Script(false).Position += goal - Place();
            Script(false).Rotation =
                Quaternion.FromToRotation(Facing(), -forward) * Script(false).Rotation;
        }
        yield return Wait(0.1f);
        float off = Vector3.Distance(Place(), goal);
        float turned = Vector3.Angle(Facing(), -forward);
        if (off > 0.01f || turned > 5f)
        {
            Fail(
                F(
                    $"setup: the Primary button stands {off * 1000f:0} mm and {turned:0} degrees off its place before the eyes"
                )
            );
            yield break;
        }

        var middle = mesh.bounds.center;
        int rim = 0;
        var points = new List<Vector3>(vertices.Length);
        for (int v = 0; v < vertices.Length; v++)
        {
            points.Add(at.TransformPoint(vertices[v]));
            if ((vertices[v] - middle).sqrMagnitude > (vertices[rim] - middle).sqrMagnitude)
                rim = v;
        }
        var blank = new MaterialPropertyBlock();
        blank.SetVector("_BaseMap_ST", new Vector4(0f, 0f, uvs[rim].x, uvs[rim].y));
        var button = at.GetComponent<MeshRenderer>();
        yield return Proved(
            InEyePixels(
                "print on the Primary button",
                points,
                button.name,
                1f,
                on =>
                {
                    if (button != null)
                        button.SetPropertyBlock(on ? null : blank);
                },
                "vr-137b-letter-eye"
            )
        );
    }

    /// <summary><c>UI.ControllerModel</c> off leaves no model on either hand, neither the runtime's nor a stand-in, and on
    /// brings the same two back. The caller restores the setting.</summary>
    IEnumerator ModelsFollowSetting()
    {
        var setting = ControllerGhostFeature.Enabled;
        if (
            !ModelShows(true, out var leftKey, out _) || !ModelShows(false, out var rightKey, out _)
        )
        {
            Fail("a controller model went away before the setting was turned off");
            yield break;
        }
        setting.Value = false;
        yield return null;
        yield return null;
        float until = Now + 0.3f;
        while (Now < until)
        {
            for (int i = 0; i < 2; i++)
                if (
                    ControllerGhosts.TryState(i == 0, out var key, out _, out var root)
                    && root != null
                    && root.gameObject.activeSelf
                )
                {
                    Fail(
                        $"UI.ControllerModel is off, and the {(i == 0 ? "left" : "right")} hand still shows {key}"
                    );
                    yield break;
                }
            yield return null;
        }
        setting.Value = true;
        bool Back(bool left) =>
            ModelShows(left, out var key, out _)
            && string.Equals(key, left ? leftKey : rightKey, StringComparison.Ordinal);
        yield return WaitFor(() => Back(true) && Back(false), 1.5f);
        if (Back(true) && Back(false))
            stepExtras.Add("UI.ControllerModel off hides both models, on brings them back");
        else
        {
            ModelShows(true, out var leftNow, out _);
            ModelShows(false, out var rightNow, out _);
            Fail(
                $"1.5 s after UI.ControllerModel went back on the hands show {leftNow ?? "nothing"} and {rightNow ?? "nothing"}, not {leftKey} and {rightKey}"
            );
        }
    }
}
