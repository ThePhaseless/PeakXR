using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PeakXR.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Sandbox;

/// <summary>
/// A third-person camera for the self-test's witness shots: the eye image cannot show where the body, hands and
/// held item really are, so a step's end is also shot from the side and the front. It renders on demand into its
/// own 1280x720 texture and never into the headset: URP adds eye passes only for a camera with no target texture
/// and <c>allowXRRendering</c> (HeadsetContext.cs:24-35), and EyeCulling's per-eye frustums (EyeCulling.cs:180-214)
/// only touch XR passes, so a manual render here leaves the eyes alone. <see cref="Place"/> picks a view that sees the
/// whole body and names what blocks it when none does. Head-locked overlays (comfort vignette, wall cue, hazes, fade)
/// are hidden for its render only: the vignette is a black disc 1 m in front of the eyes, 57 m across with depth test
/// off, so from the side its plane covered the image from the centre line out (C15/C18/C20-C22 in the #169 M0 run)
/// while the physics rays saw nothing. Shared as a source file by the observer.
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
    Transform look;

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
        RenderPipelineManager.beginCameraRendering += HideHeadLocked;
        RenderPipelineManager.endCameraRendering += ShowHeadLocked;
    }

    /// <summary>What to draw from <paramref name="look"/> (culling mask, clear), the post-processing from
    /// <paramref name="post"/> (the game's main camera, which carries the volume setup).</summary>
    public void Match(Camera look, Camera post)
    {
        this.look = look != null ? look.transform : null;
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

    /// <summary>Terrain, map geometry and Default-layer props: the palm trunk in vr.265's side shots stood
    /// between the camera and the body while the old single centre ray on terrain and map missed it. And the players'
    /// body capsules (HelperFunctions.cs:37): the camera of campfire-far's front shot stood inside the other player
    /// (#339).</summary>
    static readonly int ViewMask = LayerMask.GetMask("Terrain", "Map", "Default", "Character");
    static readonly int CharacterLayer = LayerMask.NameToLayer("Character");
    const float NearDistance = 1.6f;
    const float CameraClearance = 0.3f;
    const float ProbeShort = 0.1f;
    static readonly string[] ProbeNames = { "head", "torso", "hip", "foot_l", "foot_r" };
    static readonly Vector3[] Probes = new Vector3[5];

    // Room for whole bodies: a ray to the head or feet passes the subject's own capsules (14 of them), and a full
    // buffer drops hits in no order.
    static readonly Collider[] Overlaps = new Collider[64];
    static readonly RaycastHit[] Hits = new RaycastHit[64];
    static readonly List<string> Blockers = new();

    /// <summary>
    /// Puts the camera 2.4 m from <paramref name="subject"/> at <paramref name="headingDegrees"/> from
    /// <paramref name="flatForward"/>, 0.25 m up, looking at its centre. A view is clear when nothing on terrain, map
    /// or Default and no other player lies within 0.3 m of the camera and no ray to the head, torso, hip or feet hits
    /// one before it stops 0.1 m short (so the ground under the feet does not count), and no other player's drawn head,
    /// shoulders or chest cover the subject's face (<see cref="WitnessSight"/>); the subject's own colliders and held item are ignored. Each 45-degree heading, the asked one first, is tried at 2.4 m and then 1.6 m; with none
    /// clear the asked heading pulls in to its centre-line hit, never closer than 1.4 m. Adds <c>distance</c>,
    /// <c>heading</c>, <c>occluded</c>, <c>face</c>, <c>friends</c> and, when occluded, <c>blocked</c> (e.g. <c>torso PalmTrunk_03, camera player 2 Head</c>) to
    /// <paramref name="meta"/>; false when the view is still blocked.
    /// </summary>
    public bool Place(Character subject, Vector3 flatForward, float headingDegrees, JsonLine meta)
    {
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 1e-6f)
            flatForward = Vector3.forward;
        flatForward.Normalize();
        var centre = subject.Center;
        FillProbes(subject, centre);
        float used = headingDegrees;
        float distance = Distance;
        bool occluded = true;
        for (int i = 0; i < 16 && occluded; i++)
        {
            // 0, +45, -45, +90, -90, ...: the asked heading first, then the nearest others; each far, then near.
            int k = (i / 2 + 1) / 2;
            float h = headingDegrees + ((i / 2) % 2 == 1 ? 45f * k : -45f * k);
            float d = i % 2 == 0 ? Distance : NearDistance;
            if (Clear(subject, At(centre, flatForward, h, d), null))
            {
                used = h;
                distance = d;
                occluded = false;
            }
        }
        var pos = At(centre, flatForward, used, distance);
        if (occluded)
        {
            var far = At(centre, flatForward, headingDegrees, Distance);
            float hit = NearestHit(subject, centre, far - centre, Vector3.Distance(centre, far));
            distance = Mathf.Max(
                Floor,
                hit / Vector3.Distance(centre, far) * Distance - PullMargin
            );
            pos = At(centre, flatForward, headingDegrees, distance);
            Blockers.Clear();
            occluded = !Clear(subject, pos, Blockers);
        }
        Camera.transform.SetPositionAndRotation(
            pos,
            Quaternion.LookRotation(centre + Vector3.up * AimLift - pos, Vector3.up)
        );
        meta.Num("distance", distance)
            .Num("heading", Mathf.DeltaAngle(0f, used))
            .Bool("occluded", occluded);
        if (occluded)
            meta.Str("blocked", string.Join(", ", Blockers));
        // What the face check judged, for mp-check to judge the same (#339).
        var head = subject.Head;
        meta.Vec("face", head.x, head.y, head.z).Raw("friends", Friends(subject));
        return !occluded;
    }

    /// <summary>The torso of each other player as this client draws it, as a JSON array of points.</summary>
    static string Friends(Character subject)
    {
        var json = new StringBuilder("[");
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            if (!IsFriend(subject, all[i]))
                continue;
            var c = all[i].Center;
            json.Append(json.Length > 1 ? ",[" : "[")
                .Append(Mm(c.x))
                .Append(',')
                .Append(Mm(c.y))
                .Append(',')
                .Append(Mm(c.z))
                .Append(']');
        }
        return json.Append(']').ToString();
    }

    /// <summary>As <see cref="JsonLine"/> writes a number: to the millimetre.</summary>
    static string Mm(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Another player whose body this client draws.</summary>
    static bool IsFriend(Character subject, Character other) =>
        other != null
        && other != subject
        && other.IsPlayerControlled
        && other.gameObject.activeInHierarchy;

    static Vector3 At(Vector3 subject, Vector3 flatForward, float heading, float distance) =>
        subject + Quaternion.Euler(0f, heading, 0f) * flatForward * distance + Vector3.up * Lift;

    /// <summary>The head, torso, hip and feet; a missing part stands in as the torso.</summary>
    static void FillProbes(Character subject, Vector3 centre)
    {
        Probes[0] = subject.Head;
        Probes[1] = centre;
        var ragdoll = subject.refs != null ? subject.refs.ragdoll : null;
        var parts = ragdoll != null ? ragdoll.partDict : null;
        Probes[2] = Part(parts, BodypartType.Hip, centre);
        Probes[3] = Part(parts, BodypartType.Foot_L, centre);
        Probes[4] = Part(parts, BodypartType.Foot_R, centre);
    }

    static Vector3 Part(
        Dictionary<BodypartType, Bodypart> parts,
        BodypartType type,
        Vector3 fallback
    ) =>
        parts != null && parts.TryGetValue(type, out var part) && part != null
            ? part.transform.position
            : fallback;

    /// <summary>Whether a camera at <paramref name="pos"/> sees every probe point. With <paramref name="names"/> it
    /// collects every blocker by name; without, it stops at the first and allocates nothing.</summary>
    static bool Clear(Character subject, Vector3 pos, List<string> names)
    {
        bool clear = true;
        int n = Physics.OverlapSphereNonAlloc(
            pos,
            CameraClearance,
            Overlaps,
            ViewMask,
            QueryTriggerInteraction.Ignore
        );
        for (int i = 0; i < n; i++)
            if (Counts(subject, Overlaps[i]))
            {
                if (names == null)
                    return false;
                names.Add("camera " + Name(Overlaps[i]));
                clear = false;
                break;
            }
        for (int p = 0; p < Probes.Length; p++)
        {
            var d = Probes[p] - pos;
            float len = Mathf.Max(0f, d.magnitude - ProbeShort);
            if (len <= 0f)
                continue;
            int hit = Nearest(
                subject,
                Physics.RaycastNonAlloc(
                    pos,
                    d.normalized,
                    Hits,
                    len,
                    ViewMask,
                    QueryTriggerInteraction.Ignore
                )
            );
            if (hit < 0)
                continue;
            if (names == null)
                return false;
            names.Add(ProbeNames[p] + " " + Name(Hits[hit].collider));
            clear = false;
        }
        var all = Character.AllCharacters;
        for (int i = 0; i < all.Count; i++)
        {
            var other = all[i];
            if (!IsFriend(subject, other) || !HidesFace(pos, subject, other))
                continue;
            if (names == null)
                return false;
            names.Add($"face player {other.photonView.OwnerActorNr}");
            clear = false;
        }
        return clear;
    }

    /// <summary>Whether <paramref name="other"/>'s drawn body covers <paramref name="subject"/>'s face from
    /// <paramref name="pos"/>: mp-check's line (#339), the heads,
    /// then their shoulders and chest too.</summary>
    static bool HidesFace(Vector3 pos, Character subject, Character other)
    {
        var eye = Num(pos);
        if (WitnessSight.ColumnCovers(eye, Num(subject.Head), Num(other.Center)))
            return true;
        var face = HeadBall(subject);
        var head = HeadBall(other);
        if (WitnessSight.HeadCovers(eye, face, head))
            return true;
        var ragdoll = other.refs != null ? other.refs.ragdoll : null;
        var parts = ragdoll != null ? ragdoll.partDict : null;
        var chest = other.Center;
        return WitnessSight.BodyCovers(
            eye,
            face,
            Num(subject.data.lookDirection_Flat),
            head,
            Num(Part(parts, BodypartType.Arm_L, chest)),
            Num(Part(parts, BodypartType.Arm_R, chest)),
            Num(Part(parts, BodypartType.Hip, chest))
        );
    }

    /// <summary>The middle of a drawn head: its collider's own transform (the prefab's Head/RigCollider), which leans with
    /// the neck, or straight over the head bone without one.</summary>
    static System.Numerics.Vector3 HeadBall(Character c)
    {
        var ragdoll = c.refs != null ? c.refs.ragdoll : null;
        var parts = ragdoll != null ? ragdoll.partDict : null;
        var ball =
            parts != null && parts.TryGetValue(BodypartType.Head, out var head) && head != null
                ? head.transform.Find("RigCollider")
                : null;
        return Num(ball != null ? ball.position : c.Head + Vector3.up * WitnessSight.HeadOver);
    }

    static System.Numerics.Vector3 Num(Vector3 v) => new(v.x, v.y, v.z);

    /// <summary>Distance to the first hit that counts along <paramref name="dir"/>, or <paramref name="length"/> with none.</summary>
    static float NearestHit(Character subject, Vector3 from, Vector3 dir, float length)
    {
        int hit = Nearest(
            subject,
            Physics.RaycastNonAlloc(
                from,
                dir.normalized,
                Hits,
                length,
                ViewMask,
                QueryTriggerInteraction.Ignore
            )
        );
        return hit >= 0 ? Hits[hit].distance : length;
    }

    /// <summary>The index of the nearest of <paramref name="n"/> <see cref="Hits"/> that counts, or -1.</summary>
    static int Nearest(Character subject, int n)
    {
        int best = -1;
        for (int i = 0; i < n; i++)
            if (
                (best < 0 || Hits[i].distance < Hits[best].distance)
                && Counts(subject, Hits[i].collider)
            )
                best = i;
        return best;
    }

    /// <summary>Whether <paramref name="c"/> blocks the view: not the subject's own body or held item, and on the
    /// Character layer only another player. A zombie is on it too and stays ignored, so single-player pictures keep
    /// their place.</summary>
    static bool Counts(Character subject, Collider c)
    {
        if (c == null || c.transform.IsChildOf(subject.transform))
            return false;
        if (c.gameObject.layer == CharacterLayer)
            return IsPlayer(c, out _);
        var item = c.GetComponentInParent<Item>();
        return item == null || item != subject.data.currentItem;
    }

    /// <summary>A player's body capsule (CharacterRagdoll.cs:119), standing, fallen or passed out. The game turns the
    /// capsules of a dead, warping or carried player off (<c>ToggleCollision</c>: Character.cs:751, :1933,
    /// CharacterCarrying.cs:37) and a ghost has none, so those go unseen.</summary>
    static bool IsPlayer(Collider c, out Character who) =>
        CharacterRagdoll.TryGetCharacterFromCollider(c, out who)
        && who != null
        && who.IsPlayerControlled;

    /// <summary>A blocker for the manifest: a player by actor number and body part (every capsule is called
    /// RigCollider, and the character's own name holds the Steam name), anything else by its collider.</summary>
    static string Name(Collider c) =>
        IsPlayer(c, out var who)
            ? $"player {who.photonView.OwnerActorNr} {c.transform.parent.name}"
            : c.name;

    /// <summary>The rig head, by name (RigDriver.Create): the observer never references PeakXR, and the headset camera
    /// is the game's, placed at the head each frame, not its parent.</summary>
    const string RigHead = "PeakXR.VRRig/Head";
    static readonly List<Renderer> Found = new();
    static readonly List<Renderer> Hidden = new();

    /// <summary>Before the witness renders, turns off every drawn renderer under the rig head and the camera it
    /// matched; before any other camera renders, gives back what a render that threw left hidden, so the headset never
    /// loses its vignette or fade.</summary>
    void HideHeadLocked(ScriptableRenderContext context, Camera cam)
    {
        if (Hidden.Count > 0)
            ShowHeadLocked(context, Camera);
        if (cam != Camera)
            return;
        Hide(look);
        var head = GameObject.Find(RigHead);
        if (head != null)
            Hide(head.transform);
    }

    static void Hide(Transform root)
    {
        if (root == null)
            return;
        root.GetComponentsInChildren(false, Found);
        foreach (var r in Found)
            if (!r.forceRenderingOff)
            {
                r.forceRenderingOff = true;
                Hidden.Add(r);
            }
    }

    void ShowHeadLocked(ScriptableRenderContext context, Camera cam)
    {
        if (cam != Camera)
            return;
        foreach (var r in Hidden)
            if (r != null)
                r.forceRenderingOff = false;
        Hidden.Clear();
    }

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
        RenderPipelineManager.beginCameraRendering -= HideHeadLocked;
        RenderPipelineManager.endCameraRendering -= ShowHeadLocked;
        ShowHeadLocked(default, Camera);
        if (go != null)
            UnityEngine.Object.Destroy(go);
        if (rt != null)
        {
            rt.Release();
            UnityEngine.Object.Destroy(rt);
        }
    }
}
