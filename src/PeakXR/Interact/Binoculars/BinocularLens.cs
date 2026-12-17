using System;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Zorro.Core;

namespace PeakXR.Interact.Binoculars;

/// <summary>
/// The VR binocular view. Vanilla zooms by taking over the main camera, which in a headset is forced motion;
/// here a separate camera at the holding hand renders the zoom into a render texture, shown on an unlit quad at
/// the eyepiece, in front of the eyes once the binoculars are raised to the face, or on a world panel. The
/// image always comes from the hand-stable camera, never from moving the headset view. Resources exist only
/// while the local player holds active binoculars in VR. The game's binocular overlay feature draws on the lens
/// image only, never on the eyes. One instance, on a hidden DontDestroyOnLoad host.
/// </summary>
[DefaultExecutionOrder(10000)]
internal sealed class BinocularLens : MonoBehaviour
{
    internal static AccessTools.FieldRef<ItemActionBase, Item> ItemOf;
    internal static AccessTools.FieldRef<MainCamera, CameraOverride> CamOverride;

    // Eyepiece lens: how far (m) it stands out of the model's eye end toward the head, and quad size.
    private const float EyepieceOffset = 0.01f;
    private const float EyepieceSize = 0.05f;

    // Near-eye lens: 0.35 m ahead, 0.255 m wide, about 40 degrees of view. Leaves at 1.5x EyeDistance.
    private const float NearEyeDistance = 0.35f;
    private const float NearEyeSize = 0.255f;
    private const float NearEyeExit = 1.5f;

    /// <summary>Degrees of view the near-eye image spans (about 40); the zoom steadying measures magnification
    /// against it for every placement.</summary>
    private static readonly float NearEyeViewFov =
        2f * Mathf.Atan(NearEyeSize * 0.5f / NearEyeDistance) * Mathf.Rad2Deg;

    // Panel fallback: 0.5 m wide, 1 m ahead and slightly low; follows the head's yaw lazily.
    private const float PanelDistance = 1f;
    private const float PanelSize = 0.5f;
    private const float PanelDrop = 0.1f;
    private const float PanelFollowAngle = 30f;
    private const float PanelSettleAngle = 2f;
    private const float PanelFollowRate = 4f;

    // Keeps the binoculars' own model (held at the hand) out of the zoomed image.
    private const float LensNearClip = 0.3f;

    // Wrist-twist steps across the binoculars' whole zoom range.
    private const float TwistZoomSteps = 8f;

    // UI/Default reads its depth test from this; URP's Unlit has no depth test property at all.
    private static readonly int ZTestId = Shader.PropertyToID("unity_GUIZTestMode");
    private static readonly Action<ScriptableRenderContext, Camera> BeginRender = OnBeginCamera;
    private static readonly Action<ScriptableRenderContext, Camera> EndRender = OnEndCamera;

    /// <summary>No alpha channel: the alpha-blended UI shader then reads the image as opaque, whatever alpha the
    /// game's shaders leave in it.</summary>
    private static RenderTextureFormat LensFormat =>
        SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float)
            ? RenderTextureFormat.RGB111110Float
            : RenderTextureFormat.Default;

    private static BinocularLens instance;
    private static bool shaderWarned;

    private enum Placement
    {
        None,
        Eyepiece,
        NearEye,
        Panel,
    }

    private readonly TwistKnob knob = new();
    private readonly LimitStop zoomStop = new();

    private Action_ShowBinocularOverlay overlay;
    private Item item;

    /// <summary>The game's overlay renderer feature for these binoculars (<see cref="OverlayFeature"/>); on only while
    /// the lens camera renders.</summary>
    private ScriptableRendererFeature lensFeature;

    /// <summary>The eye end of the binoculars' model in the item's frame (<see cref="EyeEnd"/>).</summary>
    private Vector3 eyeLocal;

    private Camera lensCam;
    private RenderTexture texture;

    /// <summary>Half-size target for the small eyepiece lens (<see cref="LensCadence"/>), made on first use.</summary>
    private RenderTexture eyepieceTexture;
    private Material material;
    private GameObject quad;
    private Transform quadTransform;
    private Renderer quadRenderer;
    private EyeOnly quadGate;
    private Placement placement;

    private Vector3 panelDir;
    private bool panelFollowing;

    private bool twistValid;
    private bool twistLeft;
    private Quaternion lastHandRotation;

    /// <summary>Steadied lens forward and its damping velocity (<see cref="BinocularSteady"/>); invalid snaps.</summary>
    private bool aimValid;
    private Vector3 aimForward;
    private Vector3 aimVelocity;

    /// <summary>Binoculars were raised in VR: hand the view to the lens and keep vanilla off the headset.</summary>
    public static void Begin(Action_ShowBinocularOverlay binoculars)
    {
        // A prop never touches the overlay feature or the camera (Action_ShowBinocularOverlay.cs:26), and its
        // feature manager may never have started.
        if (!binoculars.isProp)
            Suppress(binoculars);
        Plugin.Log.LogInfo(
            $"[interact.binoculars] lens on: {binoculars.name}, prop {binoculars.isProp}, twist zoom {binoculars.cameraOverride is CameraOverride_Binoculars}"
        );
        if (instance == null)
        {
            var host = new GameObject("PeakXR.Binoculars")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            DontDestroyOnLoad(host);
            instance = host.AddComponent<BinocularLens>();
        }
        instance.Track(binoculars);
    }

    /// <summary>Binoculars were lowered: drop the lens view and its render resources.</summary>
    public static void End(Action_ShowBinocularOverlay binoculars)
    {
        if (instance != null && instance.overlay == binoculars)
            instance.Stop();
    }

    /// <summary>VR started while the local player already looks through binoculars (flat override active).</summary>
    public static void OnVRStarted()
    {
        var c = Character.localCharacter;
        if (c == null || c.data.currentItem == null)
            return;
        var binoculars = c.data.currentItem.GetComponentInChildren<Action_ShowBinocularOverlay>();
        if (binoculars != null && binoculars.binocularsActive)
            Begin(binoculars);
    }

    /// <summary>VR stopped mid-use: restore the vanilla flat zoom that the lens replaced.</summary>
    public static void OnVRStopped()
    {
        if (instance == null)
            return;
        var binoculars = instance.overlay;
        instance.Stop();
        if (
            binoculars == null
            || binoculars.isProp
            || !binoculars.binocularsActive
            || !HandAim.IsLocalHeld(ItemOf(binoculars))
        )
            return;
        // Hold mode: no VR trigger is held any more, so lower them the game's way instead of restoring the flat zoom.
        if (BinocularHold.ShouldLower(BinocularsConfig.HoldMode, true, true, usePressed: false))
        {
            binoculars.RunAction();
            return;
        }
        if (binoculars.featureManager != null)
            binoculars.featureManager.setFeatureActive(true);
        if (MainCamera.instance != null)
            MainCamera.instance.SetCameraOverride(binoculars.cameraOverride);
    }

    /// <summary>Turns off the screen-space overlay feature and clears this binoculars' camera override only.</summary>
    private static void Suppress(Action_ShowBinocularOverlay binoculars)
    {
        if (binoculars.featureManager != null)
            binoculars.featureManager.setFeatureActive(false);
        ClearOverride(binoculars);
    }

    private static void ClearOverride(Action_ShowBinocularOverlay binoculars)
    {
        var main = MainCamera.instance;
        var own = binoculars.cameraOverride;
        if (main != null && own != null && CamOverride(main) == own)
            main.SetCameraOverride(null);
    }

    /// <summary>The feature the game's manager toggles, found the same way (ItemRenderFeatureManager.cs:31-40). It is
    /// switched directly: <c>setFeatureActive</c> prints every call (:45), and the lens switches it twice a frame.</summary>
    private static ScriptableRendererFeature OverlayFeature(ItemRenderFeatureManager manager)
    {
        if (manager == null || manager.rend == null)
            return null;
        ScriptableRendererFeature found = null;
        foreach (var feature in manager.rend.rendererFeatures)
        {
            if (feature != null && feature.name == manager.featureName)
                found = feature;
        }
        return found;
    }

    private void Track(Action_ShowBinocularOverlay binoculars)
    {
        overlay = binoculars;
        item = ItemOf(binoculars);
        eyeLocal = item != null ? EyeEnd(item) : Vector3.zero;
        lensFeature = binoculars.isProp ? null : OverlayFeature(binoculars.featureManager);
        placement = Placement.None;
        twistValid = false;
        aimValid = false;
        knob.Reset();
        zoomStop.Reset();
        enabled = true;
    }

    private void Stop()
    {
        Release();
        if (lensFeature != null)
            lensFeature.SetActive(false);
        lensFeature = null;
        overlay = null;
        item = null;
        twistValid = false;
        aimValid = false;
        knob.Reset();
        enabled = false;
    }

    private void LateUpdate()
    {
        var binoculars = overlay;
        if (binoculars == null || !VRSession.Active || !binoculars.binocularsActive)
        {
            Stop();
            return;
        }
        bool held = item != null && HandAim.IsLocalHeld(item);
        // Hold mode: the use button (as PeakXR's bindings feed it to the game) was let go, so lower them through
        // the game's own toggle; its postfix then stops this lens.
        var c = Character.localCharacter;
        if (
            BinocularHold.ShouldLower(
                BinocularsConfig.HoldMode,
                binoculars.binocularsActive,
                held,
                c != null && c.input.usePrimaryIsPressed
            )
        )
        {
            binoculars.RunAction();
            return;
        }
        // Not (or no longer) in the local player's hand: free the GPU resources, keep watching in case the same
        // binoculars come back to hand still raised.
        if (!held)
        {
            Release();
            twistValid = false;
            aimValid = false;
            return;
        }
        ClearOverride(binoculars);
        var rig = VRRig.Instance;
        if (rig == null || !EnsureResources())
            return;

        bool left = LocalHold.ItemInLeftHand;
        AimLens(binoculars);
        if (!binoculars.isProp)
            LookAtSun(c);
        TwistZoom(binoculars, left);
        Place(rig);
        Cadence();
    }

    /// <summary>The eyepiece lens renders every other frame into a half-size texture; near-eye and panel views keep
    /// full rate and size (<see cref="LensCadence"/>).</summary>
    private void Cadence()
    {
        bool eyepiece = placement == Placement.Eyepiece;
        if (eyepiece && eyepieceTexture == null)
        {
            int size = LensCadence.EyepieceSize(texture.width);
            eyepieceTexture = new RenderTexture(size, size, 24, LensFormat)
            {
                name = "PeakXR.BinocularLens.Eyepiece",
            };
            eyepieceTexture.Create();
        }
        var target = eyepiece ? eyepieceTexture : texture;
        bool retargeted = lensCam.targetTexture != target;
        if (retargeted)
        {
            lensCam.targetTexture = target;
            material.mainTexture = target;
        }
        lensCam.enabled = LensCadence.Render(eyepiece, retargeted, Time.frameCount);
    }

    /// <summary>
    /// The Astronomy badge as vanilla tests it (Action_ShowBinocularOverlay.cs:40-55), but along the lens, which aims
    /// from the hand: the game's own test reads the headset's look, which need not point where the binoculars do, so
    /// <see cref="BinocularsPatches.SunLook"/> skips it in VR (self-test vr.656).
    /// </summary>
    private void LookAtSun(Character c)
    {
        var map = Singleton<MapHandler>.Instance;
        var days = DayNightManager.instance;
        if (
            c == null
            || map == null
            || days == null
            || days.sun == null
            || days.sun.intensity < 5f
            || map.GetCurrentBiome() != Biome.BiomeType.Mesa
        )
            return;
        var sun = days.sun.transform;
        if (Vector3.Angle(lensCam.transform.forward, -sun.forward) > 10f)
            return;
        var hit = HelperFunctions.LineCheck(
            c.Center + sun.forward * -1000f,
            c.Center,
            HelperFunctions.LayerType.AllPhysical
        );
        // The game skips only the character's own root (Action_ShowBinocularOverlay.cs:48-50), and a held item is its own
        // root: in VR these binoculars sit at the hand, pointed at the sun, often on that very line (self-test vr.656).
        // Grant is ThrowAchievement's public door (AchievementManager.cs:553).
        if (
            hit.transform == null
            || hit.transform.root == c.transform.root
            || (item != null && hit.transform.root == item.transform.root)
        )
            AchievementManager.Grant(ACHIEVEMENTTYPE.AstronomyBadge);
    }

    private void AimLens(Action_ShowBinocularOverlay binoculars)
    {
        var zoom = binoculars.cameraOverride;
        // From the game's own zoom camera point on the held model (item child "cameraOverride", +Z 0.28 m ahead of
        // its pivot) along the item's +Z: the view goes where the binoculars visibly point. The override's own
        // rotation is the head's look (CameraOverride_Binoculars.cs:22), so it is not used.
        Vector3 origin;
        Quaternion rotation;
        bool posed = zoom != null;
        if (posed)
        {
            origin = zoom.transform.position;
            rotation = item.transform.rotation;
        }
        else
            posed = HandAim.TryHeld(out origin, out rotation);
        float fov = Mathf.Clamp(zoom != null ? zoom.fov : 35f, 1f, 120f);
        if (posed)
        {
            // Hand tremor is magnified by the zoom: ease the aim, critically damped, longer the more it zooms.
            var raw = rotation * Vector3.forward;
            if (aimValid)
            {
                aimForward = Vector3.SmoothDamp(
                    aimForward,
                    raw,
                    ref aimVelocity,
                    BinocularSteady.SmoothTime(fov, NearEyeViewFov)
                );
                aimValid = aimForward.sqrMagnitude > 1e-4f;
            }
            if (!aimValid)
            {
                aimForward = raw;
                aimVelocity = Vector3.zero;
                aimValid = true;
            }
            var forward = aimForward.normalized;
            // Roll-free so a zoom twist does not spin the image.
            var up = Mathf.Abs(forward.y) > 0.98f ? rotation * Vector3.up : Vector3.up;
            lensCam.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(forward, up));
        }
        lensCam.fieldOfView = fov;
        if (!lensCam.enabled)
            lensCam.enabled = true;
    }

    private void TwistZoom(Action_ShowBinocularOverlay binoculars, bool left)
    {
        ref var hand = ref VRInput.Hand(left);
        if (!BinocularsConfig.TwistZoom || !hand.Tracked)
        {
            twistValid = false;
            return;
        }
        if (!twistValid || twistLeft != left)
        {
            lastHandRotation = hand.Rotation;
            twistLeft = left;
            twistValid = true;
            knob.Reset();
            return;
        }
        // Mirrored in the left hand: the same wrist turn zooms the same way in either hand (#254).
        float delta = TwistKnob.WristTwist(
            lastHandRotation.N(),
            hand.Rotation.N(),
            GripFrame.Fingers,
            left
        );
        lastHandRotation = hand.Rotation;
        // The wrist's twist rate, per real second (Speedy Mode, GameUtils.cs:84).
        int steps = knob.Update(delta, Time.unscaledDeltaTime);
        var zoom = binoculars.cameraOverride as CameraOverride_Binoculars;
        if (steps == 0 || zoom == null)
        {
            // A wrist that stopped turning re-arms the end-stop, so the next push into the limit thunks again.
            if (knob.Direction == 0)
                zoomStop.Reset();
            return;
        }
        // Positive twist about the hand's forward is counter-clockwise seen from behind the hand: zoom out.
        // AdjustFOV clamps to the item's own range (CameraOverride_Binoculars.cs:27-30).
        float range = zoom.maxFov - zoom.minFov;
        // Twisting further at the end of the zoom: one end-stop thunk, then a dead knob.
        if (zoomStop.Update(zoom.lerpedFOV, zoom.minFov, zoom.maxFov, steps > 0 ? 1 : -1))
            UI.Affordances.Affordance.EndStop(left);
        if (zoomStop.Pressing)
            return;
        zoom.AdjustFOV(steps * (range > 0f ? range / TwistZoomSteps : 5f));
        Haptics.Play(left, HapticVocabulary.Tick);
    }

    /// <summary>
    /// Lens placement from the binoculars' own eye end, never the controller grip: the prefab's <c>Hand_R</c> sits
    /// 0.25 m to the side of the model's centre, so a lens at the grip was buried in the glove (seen only when a
    /// fast swing left the welded hand lagging), and raising the eyepieces to the eyes kept the grip too far from
    /// the head for the near-eye view.
    /// </summary>
    private void Place(VRRig rig)
    {
        var head = rig.Head;
        if (head == null)
            return;
        if (BinocularsConfig.PanelMode)
        {
            PlacePanel(head);
            return;
        }

        var headPos = head.position;
        var eyeEnd = item.transform.TransformPoint(eyeLocal);
        var toHead = headPos - eyeEnd;
        float eyeDistance = toHead.magnitude;
        if (eyeDistance < 1e-3f)
            return;
        var eyepiece =
            eyeEnd + toHead * (Mathf.Min(EyepieceOffset, eyeDistance * 0.5f) / eyeDistance);
        float distance = Vector3.Distance(headPos, eyepiece);
        float enter = BinocularsConfig.EyeDistance;
        bool near =
            placement == Placement.NearEye ? distance < enter * NearEyeExit : distance < enter;

        if (near)
        {
            if (placement != Placement.NearEye || quadTransform.parent != head)
            {
                // Head-locked child: follows the HMD pose exactly, the image inside it comes from the hand.
                quadTransform.SetParent(head, false);
                quadTransform.SetLocalPositionAndRotation(
                    new Vector3(0f, 0f, NearEyeDistance),
                    Quaternion.identity
                );
                quadTransform.localScale = new Vector3(NearEyeSize, NearEyeSize, 1f);
                SetOnTop(true);
                quadGate.enabled = true;
                placement = Placement.NearEye;
            }
            return;
        }

        if (placement != Placement.Eyepiece)
        {
            quadTransform.SetParent(transform, false);
            quadTransform.localScale = new Vector3(EyepieceSize, EyepieceSize, 1f);
            SetOnTop(false);
            // A depth-tested image on the binoculars, fine to see from outside.
            quadGate.enabled = false;
            placement = Placement.Eyepiece;
        }
        if (distance > 1e-3f)
            quadTransform.SetPositionAndRotation(
                eyepiece,
                Quaternion.LookRotation(eyepiece - headPos)
            );
    }

    private void PlacePanel(Transform head)
    {
        var headPos = head.position;
        var forward = head.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-4f)
        {
            forward = head.up;
            forward.y = 0f;
        }
        if (forward.sqrMagnitude < 1e-6f)
            return;
        forward.Normalize();

        if (placement != Placement.Panel)
        {
            quadTransform.SetParent(transform, false);
            quadTransform.localScale = new Vector3(PanelSize, PanelSize, 1f);
            SetOnTop(true);
            quadGate.enabled = true;
            panelDir = forward;
            panelFollowing = false;
            placement = Placement.Panel;
        }

        float angle = Vector3.Angle(panelDir, forward);
        if (angle > PanelFollowAngle)
            panelFollowing = true;
        if (panelFollowing)
        {
            panelDir = Vector3
                .Slerp(panelDir, forward, 1f - Mathf.Exp(-PanelFollowRate * Time.deltaTime))
                .normalized;
            if (angle < PanelSettleAngle)
                panelFollowing = false;
        }
        var pos = headPos + panelDir * PanelDistance;
        pos.y -= PanelDrop;
        quadTransform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - headPos));
    }

    /// <summary>Near-eye and panel views draw over the world (the binoculars' own model sits between the eyes
    /// and the image) and over the hands, under the comfort overlays; the eyepiece lens depth-tests normally.</summary>
    private void SetOnTop(bool onTop)
    {
        material.SetInt(ZTestId, (int)(onTop ? CompareFunction.Always : CompareFunction.LessEqual));
        quadRenderer.sortingOrder = onTop ? DrawOrder.HandUi : 0;
    }

    /// <summary>The lens image shows in front of the eyes, drawn over everything nearer (self-test vr.248).</summary>
    internal static bool NearEyeOnTop =>
        instance != null
        && instance.placement == Placement.NearEye
        && instance.quadRenderer != null
        && instance.quadRenderer.enabled
        && instance.material.GetInt(ZTestId) == (int)CompareFunction.Always;

    /// <summary>Where the lens image shows now, for the self-test note.</summary>
    internal static string PlacementName =>
        instance != null ? instance.placement.ToString() : "no lens";

    /// <summary>Where the lens looks in the world, the direction <see cref="LookAtSun"/> tests, or null when no lens
    /// runs (self-test vr.656).</summary>
    internal static Vector3? LensForward =>
        instance != null && instance.enabled && instance.lensCam != null
            ? instance.lensCam.transform.forward
            : null;

    /// <summary>Where the raised binoculars' eye end is in the world, or null when no lens runs (self-test).</summary>
    internal static Vector3? EyeEndWorld =>
        instance != null && instance.item != null
            ? instance.item.transform.TransformPoint(instance.eyeLocal)
            : null;

    /// <summary>Centre of the model's rear face (lowest +Z of its meshes) in the item's frame; the pivot when it
    /// has no mesh. Runs once per raise.</summary>
    private static Vector3 EyeEnd(Item item)
    {
        var t = item.transform;
        var bounds = new Bounds();
        bool any = false;
        foreach (var filter in item.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh == null)
                continue;
            var b = filter.sharedMesh.bounds;
            var ft = filter.transform;
            for (int i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, Corner(i));
                var local = t.InverseTransformPoint(ft.TransformPoint(corner));
                if (any)
                    bounds.Encapsulate(local);
                else
                    bounds = new Bounds(local, Vector3.zero);
                any = true;
            }
        }
        return any ? new Vector3(bounds.center.x, bounds.center.y, bounds.min.z) : Vector3.zero;

        static Vector3 Corner(int i) =>
            new((i & 1) != 0 ? 1f : -1f, (i & 2) != 0 ? 1f : -1f, (i & 4) != 0 ? 1f : -1f);
    }

    private bool EnsureResources()
    {
        if (lensCam != null && texture != null && material != null && quad != null)
            return true;
        Release();

        // Built-in UI shaders every player build ships and whose depth test can be switched off: URP's Unlit has no
        // depth test property, so the near-eye image sat behind the binoculars' own model (tester: "binoculars don't
        // work"), and a build may not include it at all.
        var shader = Shader.Find("UI/Default");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
        {
            if (!shaderWarned)
                Plugin.Log.LogWarning(
                    "[interact.binoculars] no UI shader found; zoom view unavailable"
                );
            shaderWarned = true;
            return false;
        }

        int size = BinocularsConfig.LensResolution;
        texture = new RenderTexture(size, size, 24, LensFormat) { name = "PeakXR.BinocularLens" };
        texture.Create();

        Camera main = null;
        if (MainCamera.instance != null)
            MainCamera.instance.TryGetComponent(out main);

        var camObject = new GameObject("PeakXR.BinocularLens.Camera");
        camObject.transform.SetParent(transform, false);
        lensCam = camObject.AddComponent<Camera>();
        lensCam.enabled = false;
        lensCam.stereoTargetEye = StereoTargetEyeMask.None;
        lensCam.targetTexture = texture;
        // The hazes it stands inside when raised still cover the zoom, as the game's blind wash did.
        EyeOnly.Lens = lensCam;
        if (main != null)
        {
            lensCam.cullingMask = main.cullingMask;
            lensCam.clearFlags = main.clearFlags;
            lensCam.backgroundColor = main.backgroundColor;
            lensCam.farClipPlane = main.farClipPlane;
            lensCam.nearClipPlane = Mathf.Max(main.nearClipPlane, LensNearClip);
            lensCam.depth = main.depth - 1f;
        }
        else
        {
            lensCam.nearClipPlane = LensNearClip;
        }
        // Renderer index stays the pipeline default, as on the game's main camera: its fog pass keeps the zoomed
        // view as hazy as the eyes see it. A third shadow-map render and AA are not worth it for a small lens
        // image, so this camera skips both. Far clip stays the main camera's (1500 m): seeing far is the point.
        var data = lensCam.GetUniversalAdditionalCameraData();
        data.renderType = CameraRenderType.Base;
        data.allowXRRendering = false;
        data.volumeTrigger = camObject.transform;
        data.renderShadows = false;
        data.antialiasing = AntialiasingMode.None;
        if (main != null && main.TryGetComponent(out UniversalAdditionalCameraData mainData))
        {
            data.renderPostProcessing = mainData.renderPostProcessing;
            data.volumeLayerMask = mainData.volumeLayerMask;
        }

        material = new Material(shader)
        {
            name = "PeakXR.BinocularLens",
            mainTexture = texture,
            renderQueue = (int)RenderQueue.Transparent,
        };

        quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "PeakXR.BinocularLens.Quad";
        if (quad.TryGetComponent(out Collider collider))
            DestroyImmediate(collider);
        quadTransform = quad.transform;
        quadTransform.SetParent(transform, false);
        quad.TryGetComponent(out quadRenderer);
        quadRenderer.sharedMaterial = material;
        quadRenderer.shadowCastingMode = ShadowCastingMode.Off;
        quadRenderer.receiveShadows = false;
        // Near-eye and panel views are drawn on top in front of the face: mirrors and the photobooth skip them (#204).
        quadGate = EyeOnly.Add(quad);
        placement = Placement.None;

        RenderPipelineManager.beginCameraRendering -= BeginRender;
        RenderPipelineManager.beginCameraRendering += BeginRender;
        RenderPipelineManager.endCameraRendering -= EndRender;
        RenderPipelineManager.endCameraRendering += EndRender;
        return true;
    }

    private void Release()
    {
        RenderPipelineManager.beginCameraRendering -= BeginRender;
        RenderPipelineManager.endCameraRendering -= EndRender;
        if (EyeOnly.Lens == lensCam)
            EyeOnly.Lens = null;
        if (lensCam != null)
        {
            lensCam.targetTexture = null;
            Destroy(lensCam.gameObject);
        }
        if (quad != null)
            Destroy(quad);
        if (material != null)
            Destroy(material);
        if (texture != null)
        {
            texture.Release();
            Destroy(texture);
        }
        if (eyepieceTexture != null)
        {
            eyepieceTexture.Release();
            Destroy(eyepieceTexture);
        }
        lensCam = null;
        texture = null;
        eyepieceTexture = null;
        material = null;
        quad = null;
        quadTransform = null;
        quadRenderer = null;
        quadGate = null;
        placement = Placement.None;
    }

    // The lens camera must not see its own output (the near-eye quad can sit inside its frustum). The game's overlay
    // feature is on for this camera only: URP reads isActive when it builds each camera's passes, so the eyes stay clear.
    private static void OnBeginCamera(ScriptableRenderContext context, Camera camera)
    {
        var lens = instance;
        if (lens == null || camera != lens.lensCam)
            return;
        if (lens.quadRenderer != null)
            lens.quadRenderer.enabled = false;
        if (lens.lensFeature != null)
            lens.lensFeature.SetActive(true);
    }

    private static void OnEndCamera(ScriptableRenderContext context, Camera camera)
    {
        var lens = instance;
        if (lens == null || camera != lens.lensCam)
            return;
        if (lens.quadRenderer != null)
            lens.quadRenderer.enabled = true;
        if (lens.lensFeature != null)
            lens.lensFeature.SetActive(false);
    }

    private void OnDestroy()
    {
        Release();
        if (instance == this)
            instance = null;
    }
}
