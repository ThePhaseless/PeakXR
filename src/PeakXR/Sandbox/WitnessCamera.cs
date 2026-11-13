using PeakXR.Core;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Sandbox;

/// <summary>
/// A third-person camera for the self-test's witness shots: the eye image cannot show where the body, hands and
/// held item really are, so a step's end is also shot from the side and the front. It renders on demand into its
/// own 1280x720 texture and never into the headset: URP adds eye passes only for a camera with no target texture
/// and <c>allowXRRendering</c> (HeadsetContext.cs:24-35), and EyeCulling's per-eye frustums (EyeCulling.cs:180-214)
/// only touch XR passes, so a manual render here leaves the eyes alone. Shared as a source file by the observer.
/// </summary>
internal sealed class WitnessCamera
{
    public const int Width = 1280;
    public const int Height = 720;
    const float Distance = 2.4f;
    const float Floor = 1.4f;
    const float PullMargin = 0.3f;
    const float Lift = 0.25f;
    const float AimLift = 0.15f;

    readonly GameObject go;
    readonly RenderTexture rt;
    readonly UniversalAdditionalCameraData data;

    public Camera Camera { get; }

    public WitnessCamera(Camera template)
    {
        go = new GameObject("PeakXR.SelfTest.Witness");
        UnityEngine.Object.DontDestroyOnLoad(go);
        var cam = go.AddComponent<Camera>();
        cam.enabled = false;
        cam.stereoTargetEye = StereoTargetEyeMask.None;
        cam.allowMSAA = false;
        cam.fieldOfView = 55f;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 300f;
        rt = new RenderTexture(
            Width,
            Height,
            24,
            RenderTextureFormat.ARGB32,
            RenderTextureReadWrite.sRGB
        )
        {
            name = "PeakXR.SelfTest.Witness",
            antiAliasing = 1,
        };
        rt.Create();
        cam.targetTexture = rt;
        data = go.AddComponent<UniversalAdditionalCameraData>();
        data.renderType = CameraRenderType.Base;
        data.allowXRRendering = false;
        data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
        data.renderShadows = true;
        data.volumeTrigger = go.transform;
        Camera = cam;
        Match(template, template);
    }

    /// <summary>What to draw from <paramref name="look"/> (culling mask, clear), the post-processing from
    /// <paramref name="post"/> (the game's main camera, which carries the volume setup).</summary>
    public void Match(Camera look, Camera post)
    {
        if (look != null)
        {
            Camera.cullingMask = look.cullingMask;
            Camera.clearFlags = look.clearFlags;
            Camera.backgroundColor = look.backgroundColor;
        }
        if (post != null && post.TryGetComponent<UniversalAdditionalCameraData>(out var from))
        {
            data.renderPostProcessing = from.renderPostProcessing;
            data.volumeLayerMask = from.volumeLayerMask;
        }
    }

    /// <summary>
    /// Puts the camera 2.4 m from <paramref name="subject"/> at <paramref name="headingDegrees"/> from
    /// <paramref name="flatForward"/>, 0.25 m up, looking at the subject. When terrain on <paramref name="mask"/>
    /// blocks the line, the other 45-degree headings are tried; with none clear it pulls in to the hit, never
    /// closer than 1.4 m. Adds <c>distance</c>, <c>heading</c> and <c>occluded</c> to <paramref name="meta"/>;
    /// false when the view is still blocked.
    /// </summary>
    public bool Place(
        Vector3 subject,
        Vector3 flatForward,
        float headingDegrees,
        int mask,
        JsonLine meta
    )
    {
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 1e-6f)
            flatForward = Vector3.forward;
        flatForward.Normalize();
        float used = headingDegrees;
        float distance = Distance;
        bool occluded = true;
        for (int i = 0; i < 8; i++)
        {
            // 0, +45, -45, +90, -90, ...: the asked heading first, then the nearest others.
            int k = (i + 1) / 2;
            float h = headingDegrees + (i % 2 == 1 ? 45f * k : -45f * k);
            if (!Blocked(subject, At(subject, flatForward, h, Distance), mask, out _))
            {
                used = h;
                occluded = false;
                break;
            }
        }
        if (occluded)
        {
            var far = At(subject, flatForward, headingDegrees, Distance);
            Blocked(subject, far, mask, out var hit);
            float t = hit.distance / Vector3.Distance(subject, far);
            distance = Mathf.Max(Floor, t * Distance - PullMargin);
            occluded = Blocked(
                subject,
                At(subject, flatForward, headingDegrees, distance),
                mask,
                out _
            );
        }
        var pos = At(subject, flatForward, used, distance);
        Camera.transform.SetPositionAndRotation(
            pos,
            Quaternion.LookRotation(subject + Vector3.up * AimLift - pos, Vector3.up)
        );
        meta.Num("distance", distance)
            .Num("heading", Mathf.DeltaAngle(0f, used))
            .Bool("occluded", occluded);
        return !occluded;
    }

    static Vector3 At(Vector3 subject, Vector3 flatForward, float heading, float distance) =>
        subject + Quaternion.Euler(0f, heading, 0f) * flatForward * distance + Vector3.up * Lift;

    static bool Blocked(Vector3 from, Vector3 to, int mask, out RaycastHit hit) =>
        Physics.Linecast(from, to, out hit, mask, QueryTriggerInteraction.Ignore);

    /// <summary>Renders now and hands the image to <paramref name="writer"/> as <paramref name="file"/>; returns the
    /// capture's error, or null.</summary>
    public string Shoot(ShotWriter writer, string file, int stepIndex, JsonLine meta)
    {
        Camera.Render();
        return Send(writer, file, stepIndex, meta);
    }

    /// <summary>Hands the last render to <paramref name="writer"/>, for a caller that reads state the render set;
    /// returns the capture's error, or null. Unity drew the texture, so its rows need no flip.</summary>
    public string Send(ShotWriter writer, string file, int stepIndex, JsonLine meta) =>
        writer.FromTexture(rt, false, file, stepIndex, meta.Raw("cam", ShotWriter.Cam(Camera)));

    /// <summary>Destroys the camera and its texture. Not IDisposable, as above.</summary>
    public void Destroy()
    {
        if (go != null)
            UnityEngine.Object.Destroy(go);
        if (rt != null)
        {
            rt.Release();
            UnityEngine.Object.Destroy(rt);
        }
    }
}
