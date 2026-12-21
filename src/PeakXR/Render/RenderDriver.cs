using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using Zorro.Settings;

namespace PeakXR.Render;

/// <summary>
/// Applies and reverts <see cref="RenderFixesFeature"/>'s changes on <see cref="VRSession.Started"/> /
/// <see cref="VRSession.Stopped"/> and on every scene load, and names what holds the frame rate down every 5 s window.
/// Every change it makes to shared assets (URP asset, volume profiles, renderer features, game settings)
/// is recorded and restored, so flat play after a VR session looks like it did before.
/// </summary>
internal sealed class RenderDriver : MonoBehaviour
{
    private const string Tag = "[render.fixes]";

    private static RenderDriver instance;

    /// <summary>Seconds per pacing window: one verdict per window (<see cref="JudgePacing"/>).</summary>
    private const float PacingWindowSeconds = 5f;

    private readonly HashSet<VolumeComponent> disabledComponents = new();
    private readonly List<LensFlareComponentSRP> disabledFlares = new();
    private readonly List<ScriptableRendererFeature> toggledFeatures = new();
    private readonly List<bool> toggledFeatureStates = new();
    private readonly List<(OffOnSetting Setting, OffOnMode Value)> forcedSettings = new();

    private bool applied;

    /// <summary>The title menu's scene is up: its world-space menu is drawn before the post passes, so bloom lays the
    /// glow of the sunlit water over it (#435; a monitor draws the menu after them).</summary>
    private bool titleUp;

    private UniversalRenderPipelineAsset urp;
    private float savedRenderScale;

    /// <summary>The game's flat render scale, kept by <see cref="PresetForSession"/> when it wrote the VR one before
    /// <see cref="Apply"/>; -1 when nothing is preset.</summary>
    private float presetFlatScale = -1f;

    /// <summary>Eye texture width and height last seen this session (0 until the first headset frame).</summary>
    private int eyeWidth;
    private int eyeHeight;

    /// <summary>Times the eye textures changed size this session after the first headset frame: vr.00 expects none at
    /// start, since a resize right after the first frame showed the picture in a corner of the eye (#316).</summary>
    internal static int EyeTextureResizes { get; private set; }

    /// <summary>Eye texture resizes while <see cref="LiveRenderScale"/> was off, over the whole launch: a session
    /// keeps its eye size, so each one is a bug (self-test steps fail on it).</summary>
    internal static int UnplannedEyeResizes { get; private set; }

    /// <summary>
    /// The render scale this VR session runs at, taken from <c>Render.RenderScale</c> when it starts; -1 between
    /// sessions. A change waits for the next session: on SteamVR 2.19 under Proton a smaller eye size set mid-session
    /// showed in the top-left corner of the eye over the old picture (#316, b51 rs2 and mc1). SteamVR makes new images
    /// for a swapchain only when it grows past the session's largest (xrclient: "Created remote Vulkan image" after a
    /// grow, none after a shrink), and shows the whole of the larger image.
    /// </summary>
    private float sessionScale = -1f;

    /// <summary>The pending Render.RenderScale last logged as waiting for the next VR start (-1: none).</summary>
    private float loggedPending = -1f;

    /// <summary>Frame <see cref="EndLiveRenderScale"/> ran: the restore it applies resizes the eyes a frame or two later.</summary>
    private static int liveEndFrame = -10;

    /// <summary>Self-test only (perf A/B variants): <c>Render.RenderScale</c> applies mid-session, which still sets
    /// the rendered pixel count the variants measure; headset shots after a drop show the corner (#316).</summary>
    internal static bool LiveRenderScale { get; private set; }
    private UpscalingFilterSelection savedUpscaling;
    private int savedMsaa;
    private float savedShadowDistance;
    private int savedCascades;

    /// <summary>The game's Shadow Distance setting, listened to while VR is applied (<see cref="OnGameShadowDistance"/>).</summary>
    private ShadowDistanceSettings gameShadowDistance;
    private int savedShadowResolution;
    private int savedSoftness;

    /// <summary>UniversalRenderPipelineAsset.softShadowQuality is internal (URP 17.3).</summary>
    private static readonly System.Reflection.PropertyInfo SoftShadowQuality =
        typeof(UniversalRenderPipelineAsset).GetProperty(
            "softShadowQuality",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
        );
    private int savedTargetFrameRate;
    private int savedVSync;

    private MainCamera boundMain;
    private UniversalAdditionalCameraData boundCameraData;
    private AntialiasingMode savedAntialiasing;
    private const float QualityDelay = 0.4f;
    private float qualityDueAt = -1f;

    /// <summary>The saved Render.MSAA last logged as held at 1 by foveation (0: none), so the line shows once per value.</summary>
    private int loggedHold;

    private EyeMatrixFeature eyeMatrices;
    private ScriptableRendererData eyeMatricesOn;

    /// <summary>Pacing seen in the last window; logged when it changes.</summary>
    private PacingVerdict pacing = PacingVerdict.OnRate;
    private int pacingWindows;
    private bool pacingNoticeShown;

    /// <summary>Hot windows in a row before the player is told the headset rate is out of the GPU's reach.</summary>
    private const int PacingNoticeWindows = 3;

    private void OnEnable()
    {
        instance = this;
        VRSession.Started += Apply;
        VRSession.Stopped += Revert;
        SceneManager.sceneLoaded += OnSceneLoaded;
        RenderFixesFeature.RenderScale.SettingChanged += OnQualityChanged;
        RenderFixesFeature.Msaa.SettingChanged += OnQualityChanged;
        // Foveation on holds MSAA at 1, off gives the saved count back (RenderFixesFeature.EffectiveMsaa).
        RenderFixesFeature.Foveation.SettingChanged += OnQualityChanged;
        RenderFixesFeature.EdgeDetection.SettingChanged += OnQualityChanged;
        RenderFixesFeature.ShadowDistance.SettingChanged += OnQualityChanged;
        RenderFixesFeature.ShadowCascades.SettingChanged += OnQualityChanged;
        RenderFixesFeature.ShadowResolution.SettingChanged += OnQualityChanged;
        RenderFixesFeature.ShadowSoftness.SettingChanged += OnQualityChanged;
        RenderFixesFeature.ComfortSettings.SettingChanged += OnComfortSettingsChanged;
        RenderFixesFeature.LensFlare.SettingChanged += OnLensFlareChanged;
        RenderFixesFeature.SharedEyeCulling.SettingChanged += OnSharedEyeCullingChanged;
        if (VRSession.Active)
            Apply();
    }

    private void OnDisable()
    {
        VRSession.Started -= Apply;
        VRSession.Stopped -= Revert;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        RenderFixesFeature.RenderScale.SettingChanged -= OnQualityChanged;
        RenderFixesFeature.Msaa.SettingChanged -= OnQualityChanged;
        RenderFixesFeature.Foveation.SettingChanged -= OnQualityChanged;
        RenderFixesFeature.EdgeDetection.SettingChanged -= OnQualityChanged;
        RenderFixesFeature.ShadowDistance.SettingChanged -= OnQualityChanged;
        RenderFixesFeature.ShadowCascades.SettingChanged -= OnQualityChanged;
        RenderFixesFeature.ShadowResolution.SettingChanged -= OnQualityChanged;
        RenderFixesFeature.ShadowSoftness.SettingChanged -= OnQualityChanged;
        RenderFixesFeature.ComfortSettings.SettingChanged -= OnComfortSettingsChanged;
        RenderFixesFeature.LensFlare.SettingChanged -= OnLensFlareChanged;
        RenderFixesFeature.SharedEyeCulling.SettingChanged -= OnSharedEyeCullingChanged;
        Revert();
    }

    private void Apply()
    {
        if (applied)
            return;
        applied = true;

        savedTargetFrameRate = Application.targetFrameRate;
        savedVSync = QualitySettings.vSyncCount;
        Application.targetFrameRate = -1;
        QualitySettings.vSyncCount = 0;

        urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null)
        {
            savedRenderScale = presetFlatScale >= 0f ? presetFlatScale : urp.renderScale;
            savedUpscaling = urp.upscalingFilter;
            savedMsaa = urp.msaaSampleCount;
            savedShadowDistance = urp.shadowDistance;
            savedCascades = urp.shadowCascadeCount;
            savedShadowResolution = urp.mainLightShadowmapResolution;
            savedSoftness = Softness;
        }
        else
        {
            Plugin.Log.LogWarning($"{Tag} No URP asset active; render scale and MSAA left alone");
        }
        presetFlatScale = -1f;
        if (sessionScale < 0f)
            sessionScale = RenderFixesFeature.RenderScale.Value;
        pacing = PacingVerdict.OnRate;
        pacingWindows = 0;
        eyeWidth = 0;
        eyeHeight = 0;
        EyeTextureResizes = 0;
        FrameClock.ResetAll();
        ApplyQuality();
        AddEyeMatrices();
        ApplyScene();
        PerfProbe.Install();

        XRSettings.renderViewportScale = 1f;
        Plugin.Log.LogInfo(
            $"{Tag} Applied: renderScale {sessionScale:0.00} (XR display {(XRRuntimeInfo.Display != null ? XRRuntimeInfo.Display.scaleOfAllRenderTargets : 0f):0.00}), MSAA {(urp != null ? urp.msaaSampleCount : 0)}x "
                + $"(configured {RenderFixesFeature.Msaa.Value}x{(urp != null && IsDeferred(urp) ? ", Deferred forces 1" : "")}{(RenderFixesFeature.MsaaLocked ? ", held at 1 by foveation" : "")}), "
                + $"upscaling Linear, AA {RenderFixesFeature.Antialiasing.Value}, "
                + "FPS cap and VSync off (the runtime paces frames)"
        );
    }

    /// <summary>
    /// Called as the OpenXR session begins (PeakXRSessionFeature.OnSessionBegin, inside the provider's start), before the
    /// first headset frame. URP passes its render scale to the XR display only while a camera renders
    /// (UniversalRenderPipeline.InitializeStackedCameraData, shipped URP 17.3), and the provider sizes the eye swapchains
    /// before that: with the flat scale still on the asset, the runtime made them at full size for one frame and again
    /// at Render.RenderScale the next, and SteamVR 2.19 under Proton kept showing the full-size image with the game in
    /// its top-left corner (#316). <see cref="Apply"/> runs too late for that frame after a runtime restart (the
    /// session comes back in a coroutine; xr.bootstrap sees it a frame later), so the asset and the display get the VR
    /// scale here. The provider makes the swapchains at the first headset frame, not at display start: b50's
    /// xrclient log shows CreateSwapchain 0.8 s after xrCreateSession, right before the first xrEndFrame. Unity's own
    /// dynamic resolution feature presets the display scale too, earlier, at instance creation.
    /// </summary>
    internal static void PresetForSession()
    {
        if (instance == null || instance.applied)
            return;
        if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset asset)
            return;
        if (instance.presetFlatScale < 0f)
            instance.presetFlatScale = asset.renderScale;
        instance.sessionScale = RenderFixesFeature.RenderScale.Value;
        asset.renderScale = instance.sessionScale;
        XRSystem.SetRenderScale(XrRenderScale.Display(asset.renderScale));
        Plugin.Log.LogInfo(
            $"{Tag} session begun: render scale {asset.renderScale:0.00} preset (flat {instance.presetFlatScale:0.00})"
        );
    }

    /// <summary>The session stopped before <see cref="Apply"/> (VR never came up): flat play gets its own scale back.</summary>
    internal static void UndoPreset()
    {
        if (instance == null || instance.applied || instance.presetFlatScale < 0f)
            return;
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset asset)
            asset.renderScale = instance.presetFlatScale;
        Plugin.Log.LogInfo(
            $"{Tag} VR stopped before it applied: flat render scale {instance.presetFlatScale:0.00} back"
        );
        instance.presetFlatScale = -1f;
        instance.sessionScale = -1f;
    }

    /// <summary>Self-test: <c>Render.RenderScale</c> changes apply mid-session from now on (<see cref="LiveRenderScale"/>).</summary>
    internal static void BeginLiveRenderScale() => LiveRenderScale = true;

    /// <summary>Self-test: the session keeps the setting's value as it is now, applied at once, and later changes wait
    /// for the next session again.</summary>
    internal static void EndLiveRenderScale()
    {
        LiveRenderScale = false;
        liveEndFrame = Time.frameCount;
        if (instance == null || !instance.applied)
            return;
        instance.sessionScale = RenderFixesFeature.RenderScale.Value;
        // With the headset off the apply waits in Update, as every quality change does.
        if (IdlePacing)
            instance.qualityDueAt = Time.unscaledTime;
        else
        {
            instance.qualityDueAt = -1f;
            instance.ApplyQuality();
        }
    }

    private void Revert()
    {
        if (!applied)
            return;
        applied = false;
        IdlePacing = false;
        sessionScale = -1f;
        loggedPending = -1f;
        loggedHold = 0;

        Application.targetFrameRate = savedTargetFrameRate;
        QualitySettings.vSyncCount = savedVSync;
        gameShadowDistance?.UnregisterListener(OnGameShadowDistance);
        gameShadowDistance = null;
        if (urp != null)
        {
            urp.renderScale = savedRenderScale;
            urp.upscalingFilter = savedUpscaling;
            urp.msaaSampleCount = savedMsaa;
            urp.shadowDistance = savedShadowDistance;
            urp.shadowCascadeCount = savedCascades;
            urp.mainLightShadowmapResolution = savedShadowResolution;
            Softness = savedSoftness;
        }
        foreach (var c in disabledComponents)
            if (c != null)
                c.active = true;
        disabledComponents.Clear();
        RestoreLensFlares();
        RestoreFeatures();
        RemoveEyeMatrices();
        EyeCulling.Uninstall();
        RestoreSettings();
        UnbindCamera();
        XRSettings.renderViewportScale = 1f;
        ReapplyGameSettings();
        Plugin.Log.LogInfo($"{Tag} Reverted for flat play");
    }

    /// <summary>Adds <see cref="EyeMatrixFeature"/> to the game's renderer (URP_Renderer); URP rebuilds the renderer
    /// once on the next frame (ScriptableRendererData.SetDirty).</summary>
    private void AddEyeMatrices()
    {
        if (urp == null || eyeMatricesOn != null || urp.rendererDataList.Length == 0)
            return;
        var data = urp.rendererDataList[0];
        if (data == null)
            return;
        if (eyeMatrices == null)
        {
            eyeMatrices = ScriptableObject.CreateInstance<EyeMatrixFeature>();
            eyeMatrices.name = "PeakXR eye matrices";
            eyeMatrices.hideFlags = HideFlags.DontUnloadUnusedAsset;
        }
        data.rendererFeatures.Add(eyeMatrices);
        data.SetDirty();
        eyeMatricesOn = data;
    }

    private void RemoveEyeMatrices()
    {
        if (eyeMatricesOn == null)
            return;
        eyeMatricesOn.rendererFeatures.Remove(eyeMatrices);
        eyeMatricesOn.SetDirty();
        eyeMatricesOn = null;
    }

    /// <summary>The settings whose ApplyValue is skipped in VR may have changed in the game menu meanwhile: apply
    /// their current values now instead of the ones saved at Apply.</summary>
    private static void ReapplyGameSettings()
    {
        var handler = GameHandler.Instance != null ? GameHandler.Instance.SettingsHandler : null;
        if (handler == null)
            return;
        handler.GetSetting<RenderScaleSetting>()?.ApplyValue();
        handler.GetSetting<FPSCapSetting>()?.ApplyValue();
        handler.GetSetting<VSyncSetting>()?.ApplyValue();
        handler.GetSetting<ShadowDistanceSettings>()?.ApplyValue();
    }

    /// <summary>A Volume enabled after the scene loaded (item VFX such as the warp compass, WarpCompassVFX.cs:7-9).</summary>
    internal static void OnVolumeEnabled(Volume volume)
    {
        if (instance == null || !instance.applied)
            return;
        instance.DisableIn(volume.sharedProfile);
        if (volume.HasInstantiatedProfile())
            instance.DisableIn(volume.profile);
    }

    /// <summary>Applied otherwise only at XR start and scene load; the settings tab changes it live.</summary>
    private void OnComfortSettingsChanged(object sender, System.EventArgs e)
    {
        if (!applied)
            return;
        if (RenderFixesFeature.ComfortSettings.Value)
            ForceComfortSettings();
        else
            RestoreSettings();
    }

    /// <summary>The settings tab turns shared eye culling off at once; on, it comes back on the next frame (Update).</summary>
    private void OnSharedEyeCullingChanged(object sender, System.EventArgs e)
    {
        if (!RenderFixesFeature.SharedEyeCulling.Value)
            EyeCulling.Uninstall();
    }

    /// <summary>Debounced: a slider drag in the settings tab fires every tick, and an MSAA change reallocates the eye
    /// textures, so the value is applied once it has been still for a moment.</summary>
    private void OnQualityChanged(object sender, System.EventArgs e) =>
        qualityDueAt = Time.unscaledTime + QualityDelay;

    /// <summary>The game's Shadow Distance changed in its menu during VR. Its ApplyValue is skipped then
    /// (RenderPatches.ShadowDistanceApply), so the cap's base takes the values it would have written
    /// (ShadowDistanceSettings.ApplyValue, ShadowDistanceSettings.cs:17-41); an unknown value keeps the old base.</summary>
    private void OnGameShadowDistance(Setting setting)
    {
        if (!applied || setting is not ShadowDistanceSettings s)
            return;
        (savedShadowDistance, savedCascades) = s.Value switch
        {
            ShadowDistanceSettings.ShadowDistanceQuality.High => (200f, 2),
            ShadowDistanceSettings.ShadowDistanceQuality.Medium => (150f, 2),
            ShadowDistanceSettings.ShadowDistanceQuality.Low => (75f, 1),
            ShadowDistanceSettings.ShadowDistanceQuality.Off => (0f, 1),
            _ => (savedShadowDistance, savedCascades),
        };
        qualityDueAt = Time.unscaledTime + QualityDelay;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!applied)
            return;
        ApplyScene();
        // Loading frames say nothing about the new scene.
        FrameClock.Pacing.Reset();
    }

    /// <summary>URP asset and renderer features: the session's render scale (<see cref="sessionScale"/>), MSAA,
    /// linear upscaling (STP is temporal and needs TAA, which is off in VR),
    /// and the shadow caps: distance, cascades, map size and soft filtering (the shadow maps render for each eye pass). API:
    /// https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.0/api/UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset.html</summary>
    private void ApplyQuality()
    {
        if (urp == null)
            return;
        float wanted = RenderFixesFeature.RenderScale.Value;
        if (LiveRenderScale || sessionScale < 0f)
            sessionScale = wanted;
        else if (wanted != sessionScale && wanted != loggedPending)
        {
            loggedPending = wanted;
            Plugin.Log.LogInfo(
                $"{Tag} Render.RenderScale {wanted:0.00} applies at the next VR start; this session keeps {sessionScale:0.00} (#316)"
            );
        }
        urp.renderScale = sessionScale;
        // The value URP passes to the XR display at its next camera render; written now too (#316, PresetForSession).
        XRSystem.SetRenderScale(XrRenderScale.Display(urp.renderScale));
        urp.upscalingFilter = UpscalingFilterSelection.Linear;
        // Deferred renders without MSAA, but XR would still allocate multisampled eye textures and resolve them.
        int msaa = RenderFixesFeature.EffectiveMsaa;
        urp.msaaSampleCount = IsDeferred(urp) ? 1 : msaa;
        int saved = RenderFixesFeature.Msaa.Value;
        if (msaa == saved)
            loggedHold = 0;
        else if (saved != loggedHold)
        {
            loggedHold = saved;
            Plugin.Log.LogInfo(
                $"{Tag} Render.MSAA {saved} held at 1 while foveated rendering is on"
            );
        }
        urp.shadowDistance = Mathf.Min(
            savedShadowDistance,
            RenderFixesFeature.ShadowDistance.Value
        );
        urp.shadowCascadeCount = ShadowCap.Apply(
            savedCascades,
            RenderFixesFeature.ShadowCascades.Value
        );
        urp.mainLightShadowmapResolution = ShadowCap.Apply(
            savedShadowResolution,
            RenderFixesFeature.ShadowResolution.Value
        );
        Softness = ShadowCap.Apply(savedSoftness, RenderFixesFeature.ShadowSoftness.Value);

        RestoreFeatures();
        foreach (var data in urp.rendererDataList)
        {
            if (data == null)
                continue;
            foreach (var feature in data.rendererFeatures)
            {
                // SCPE EdgeDetection reconstructs normals from per-eye depth and EyeMatrixFeature's per-eye projection;
                // it is correct in MultiPass and only switched off on request (cost). Matched by name: sc.posteffects is
                // not referenced.
                if (feature == null || !feature.GetType().Name.Contains("EdgeDetection"))
                    continue;
                toggledFeatures.Add(feature);
                toggledFeatureStates.Add(feature.isActive);
                feature.SetActive(feature.isActive && RenderFixesFeature.EdgeDetection.Value);
            }
        }
    }

    /// <summary>The asset's soft-shadow quality (1 low to 3 high); a sun light set to its own quality ignores it.</summary>
    private int Softness
    {
        get => SoftShadowQuality != null ? (int)SoftShadowQuality.GetValue(urp) : 0;
        set
        {
            if (SoftShadowQuality != null && value > 0)
                SoftShadowQuality.SetValue(
                    urp,
                    System.Enum.ToObject(SoftShadowQuality.PropertyType, value)
                );
        }
    }

    private static bool IsDeferred(UniversalRenderPipelineAsset asset)
    {
        var list = asset.rendererDataList;
        return list.Length > 0
            && list[0]
                is UniversalRendererData
                {
                    renderingMode: RenderingMode.Deferred or RenderingMode.DeferredPlus
                };
    }

    private void RestoreFeatures()
    {
        for (int i = 0; i < toggledFeatures.Count; i++)
            if (toggledFeatures[i] != null)
                toggledFeatures[i].SetActive(toggledFeatureStates[i]);
        toggledFeatures.Clear();
        toggledFeatureStates.Clear();
    }

    /// <summary>Self-test: the title's bloom cut is still recorded, so some Bloom is held off.</summary>
    internal static bool HoldsBloomOff
    {
        get
        {
            if (instance == null)
                return false;
            foreach (var c in instance.disabledComponents)
                if (c is Bloom)
                    return true;
            return false;
        }
    }

    private void ApplyScene()
    {
        // The same sign of the title as TitleStage.OnSceneLoaded.
        titleUp = FindAnyObjectByType<MainMenu>() != null;
        // The airport and the island use the same profile asset.
        if (!titleUp && RestoreComponents<Bloom>() > 0)
            Plugin.Log.LogInfo($"{Tag} Bloom back on past the title");
        DisableComfortEffects();
        ForceComfortSettings();
        ListenGameShadowDistance();
    }

    /// <summary>Listens to the game's Shadow Distance once GameHandler has made its settings (GameHandler.cs:174),
    /// which a VR start can come before; each scene load tries again.</summary>
    private void ListenGameShadowDistance()
    {
        var handler = GameHandler.Instance != null ? GameHandler.Instance.SettingsHandler : null;
        if (gameShadowDistance != null || handler == null)
            return;
        gameShadowDistance = handler.GetSetting<ShadowDistanceSettings>();
        gameShadowDistance?.RegisterListener(OnGameShadowDistance);
    }

    /// <summary>
    /// Turns off view effects that make VR users sick or break stereo, in every Volume profile of the loaded
    /// scenes (found by component type, never by object name): MotionBlur (Fall/PassOut volumes),
    /// LensDistortion and ChromaticAberration (warp, sugar rush, soul statue), DepthOfField (blur volume),
    /// FilmGrain (cold), Vignette (base look; the comfort vignette replaces it), ScreenSpaceLensFlare (a per-eye
    /// pass whose flares differ between the eyes), and Bloom while the title is up
    /// (<see cref="titleUp"/>). Unless <c>Render.LensFlare</c> is on, also the sun's data-driven
    /// <see cref="LensFlareComponentSRP"/> (DayNightManager.lensFlare, DayNightManager.cs:66, intensity at :425): in
    /// MultiPass URP places and occludes it with the mono camera's matrices for both eyes
    /// (PostProcessPassRenderGraph.RenderLensFlareDataDriven), so it sits apart in each eye or shows in one only.
    /// </summary>
    private void DisableComfortEffects()
    {
        int before = disabledComponents.Count;
        foreach (
            var volume in FindObjectsByType<Volume>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None
            )
        )
        {
            DisableIn(volume.sharedProfile);
            if (volume.HasInstantiatedProfile())
                DisableIn(volume.profile);
        }
        int flaresBefore = disabledFlares.Count;
        if (!RenderFixesFeature.LensFlare.Value)
            foreach (
                var flare in FindObjectsByType<LensFlareComponentSRP>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None
                )
            )
                if (flare.enabled)
                {
                    flare.enabled = false;
                    disabledFlares.Add(flare);
                }
        if (disabledComponents.Count != before || disabledFlares.Count != flaresBefore)
            Plugin.Log.LogInfo(
                $"{Tag} Disabled {disabledComponents.Count - before} post effect(s) and {disabledFlares.Count - flaresBefore} lens flare(s) unsafe in VR"
            );
    }

    /// <summary>The settings tab turns <c>Render.LensFlare</c> on or off live.</summary>
    private void OnLensFlareChanged(object sender, System.EventArgs e)
    {
        if (!applied)
            return;
        if (RenderFixesFeature.LensFlare.Value)
            RestoreLensFlares();
        else
            DisableComfortEffects();
    }

    private void RestoreLensFlares()
    {
        foreach (var flare in disabledFlares)
            if (flare != null)
                flare.enabled = true;
        disabledFlares.Clear();
        RestoreComponents<ScreenSpaceLensFlare>();
    }

    /// <summary>Switches the recorded components of one type back on; returns how many.</summary>
    private int RestoreComponents<T>()
        where T : VolumeComponent =>
        disabledComponents.RemoveWhere(c =>
        {
            if (c is not T)
                return false;
            c.active = true;
            return true;
        });

    private void DisableIn(VolumeProfile profile)
    {
        if (profile == null)
            return;
        var list = profile.components;
        for (int i = 0; i < list.Count; i++)
        {
            var c = list[i];
            if (
                c != null
                && c.active
                && (
                    c
                        is MotionBlur
                            or LensDistortion
                            or ChromaticAberration
                            or DepthOfField
                            or FilmGrain
                            or Vignette
                    || (c is ScreenSpaceLensFlare && !RenderFixesFeature.LensFlare.Value)
                    || (c is Bloom && titleUp)
                )
            )
            {
                c.active = false;
                disabledComponents.Add(c);
            }
        }
    }

    /// <summary>
    /// HeadBobSetting ON swaps the local animator to the no-bob controller (CharacterAnimations.cs:152, read
    /// every Update at :160), so the head bone the view anchors to does not bob. PhotosensitiveSetting ON halves
    /// and caps shake (GamefeelHandler.cs:46) and softens ScreenVFX; GUIManager caches it at Start
    /// (GUIManager.cs:351), so its field is set too. Values are set in memory only, never saved.
    /// </summary>
    private void ForceComfortSettings()
    {
        if (!RenderFixesFeature.ComfortSettings.Value || GameHandler.Instance == null)
            return;
        var handler = GameHandler.Instance.SettingsHandler;
        if (handler == null)
            return;
        Force(handler.GetSetting<HeadBobSetting>());
        Force(handler.GetSetting<PhotosensitiveSetting>());
        var gui = GUIManager.instance;
        if (gui != null)
            gui.photosensitivity = true;
    }

    /// <summary>Photosensitive mode is on in VR only because <see cref="ForceComfortSettings"/> turned it on; the
    /// player's own setting is off.</summary>
    internal static bool PhotosensitiveForced
    {
        get
        {
            if (instance == null)
                return false;
            foreach (var (setting, _) in instance.forcedSettings)
                if (setting is PhotosensitiveSetting)
                    return true;
            return false;
        }
    }

    private void Force(OffOnSetting setting)
    {
        if (setting == null || setting.Value == OffOnMode.ON)
            return;
        forcedSettings.Add((setting, setting.Value));
        RenderPatches.OffOnValueSetter.Invoke(setting, [OffOnMode.ON]);
    }

    private void RestoreSettings()
    {
        foreach (var (setting, value) in forcedSettings)
            RenderPatches.OffOnValueSetter.Invoke(setting, [value]);
        forcedSettings.Clear();
        var gui = GUIManager.instance;
        if (gui != null && GameHandler.Instance != null)
            gui.photosensitivity =
                GameHandler.Instance.SettingsHandler.GetSetting<PhotosensitiveSetting>().Value
                == OffOnMode.ON;
    }

    private void Update()
    {
        // Not while the headset is off: MSAA (and the perf sweep's live render scale) make the provider recreate the
        // eye swapchains, which a session past STOPPING may be losing (xrCreateSwapchain: XR_ERROR_SESSION_LOST) and
        // which nothing would show anyway; the change lands once the headset shows frames again.
        if (qualityDueAt >= 0f && Time.unscaledTime >= qualityDueAt && !IdlePacing)
        {
            qualityDueAt = -1f;
            if (applied)
                ApplyQuality();
        }
        if (!applied || !VRSession.Active)
            return;
        WatchEyeTextureSize();
        // Here, not in Apply: rig.camera's StereoWidth sets its layout override on VRSession.Started too, and the shared
        // culling must chain after it to see the widened eyes.
        EyeCulling.Install();
        // Paced frames say nothing about the GPU: they would read as a slow one.
        if (PaceWhileHidden())
            return;
        BindCamera();
        FrameClock.Tick();
        LogFrameTiming();
        UpdatePacing();
    }

    /// <summary>Counts and logs eye texture resizes (<see cref="EyeTextureResizes"/>, <see cref="UnplannedEyeResizes"/>).</summary>
    private void WatchEyeTextureSize()
    {
        int w = XRSettings.eyeTextureWidth;
        int h = XRSettings.eyeTextureHeight;
        if (w <= 0 || h <= 0 || (w == eyeWidth && h == eyeHeight))
            return;
        if (eyeWidth > 0)
        {
            EyeTextureResizes++;
            bool live = LiveRenderScale || Time.frameCount - liveEndFrame <= 3;
            if (!live)
                UnplannedEyeResizes++;
            Plugin.Log.LogInfo(
                $"{Tag} eye texture {eyeWidth}x{eyeHeight} -> {w}x{h} (render scale {CurrentScale:0.00}{(live ? ", self-test live scale" : "")})"
            );
        }
        eyeWidth = w;
        eyeHeight = h;
    }

    /// <summary>The game paces itself at <see cref="XRFocus.IdleHz"/>: the headset shows none of its frames (self-test).</summary>
    internal static bool IdlePacing { get; private set; }

    private long paceStamp;

    /// <summary>
    /// Headset off (OpenXR SYNCHRONIZED, STOPPING, IDLE; OpenVR proximity off or standby; <see cref="XRFocus.Hidden"/>):
    /// the runtime stops pacing frames once the session ends (SteamVR in standby too), and with the FPS cap and VSync
    /// off for VR (<see cref="Apply"/>) the game then runs as fast as the GPU allows, behind a flat desktop view. Unity's own cap cannot help: "XR platforms ignore both
    /// QualitySettings.vSyncCount and Application.targetFrameRate. Instead, the XR SDK controls the frame rate"
    /// (https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/application/targetframerate), so the
    /// frame sleeps out the rest of an idle-rate frame itself. Nothing is changed, so nothing waits to be restored.
    /// </summary>
    /// <returns>True while pacing: the frame-timing windows skip these frames.</returns>
    private bool PaceWhileHidden()
    {
        bool hidden = XRBootstrapDriver.HeadsetHidden;
        if (hidden != IdlePacing)
        {
            IdlePacing = hidden;
            paceStamp = System.Diagnostics.Stopwatch.GetTimestamp();
            FrameClock.ResetAll();
            Plugin.Log.LogInfo(
                hidden
                    ? $"{Tag} headset shows no frames ({XRBootstrapDriver.FocusSource}): pacing at {XRFocus.IdleHz} fps"
                    : $"{Tag} headset shows frames again: the runtime paces"
            );
        }
        if (!hidden)
            return false;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        int ms = XRFocus.IdleSleepMs(
            (now - paceStamp) / (double)System.Diagnostics.Stopwatch.Frequency
        );
        if (ms > 0)
            System.Threading.Thread.Sleep(ms);
        paceStamp = System.Diagnostics.Stopwatch.GetTimestamp();
        return true;
    }

    private static void LogFrameTiming()
    {
        float every = RenderFixesFeature.FrameTimingLogSeconds.Value;
        // Debug mode keeps the frame line coming even when the player turned it off.
        if (Diagnostics.DebugLog.Verbose && !(every > 0f && every <= 10f))
            every = 10f;
        if (!(every > 0f) || FrameClock.Log.Seconds < every)
            return;
        var report = FrameClock.Summarize(FrameClock.Log);
        FrameClock.Log.Reset();
        Plugin.Log.LogInfo($"{Tag} frames: {report.Line(CurrentScale)}");
    }

    /// <summary>Eye resolution now: the URP render scale.</summary>
    internal static float CurrentScale =>
        instance != null && instance.urp != null ? instance.urp.renderScale : 1f;

    /// <summary>One <see cref="JudgePacing"/> per <see cref="PacingWindowSeconds"/> of frames the player saw.</summary>
    private void UpdatePacing()
    {
        // Throttled (dashboard), loading or blacked-out frames say nothing about the GPU (#151): the window holds none
        // of them and starts afresh once the player sees the game with focus again.
        if (!FramePacing.Measured(VRSession.HasFocus, LoadingScreenHandler.loading, FadeView.Alpha))
            FrameClock.Pacing.Reset();
        else if (FrameClock.Pacing.Seconds >= PacingWindowSeconds)
        {
            var report = FrameClock.Summarize(FrameClock.Pacing);
            FrameClock.Pacing.Reset();
            JudgePacing(report);
        }
    }

    /// <summary>
    /// Names what holds the frame rate down (<see cref="FramePacing"/>): the game's FPS cap and VSync are off in VR, so a
    /// frame interval locked to a multiple of the budget is the runtime showing a fraction of the refresh and
    /// reprojecting (SteamVR on a 120 Hz Quest: 60 Hz). Logged when the verdict changes; after
    /// <see cref="PacingNoticeWindows"/> GPU-bound windows in a row, the player gets one wrist notice that points at
    /// <c>Render.RenderScale</c> and, when one fits, the refresh rate the GPU keeps up with.
    /// </summary>
    private void JudgePacing(in FrameClock.Report report)
    {
        if (!report.Trusted || report.Interval.Empty)
            return;
        var verdict = FramePacing.Judge(report.Interval.P50, report.Gpu.P95, report.BudgetMs);
        pacingWindows = verdict == pacing ? pacingWindows + 1 : 1;
        if (verdict != pacing)
        {
            pacing = verdict;
            Plugin.Log.LogInfo($"{Tag} pacing: {PacingLine(report, verdict)}");
        }
        if (
            verdict != PacingVerdict.GpuBound
            || pacingNoticeShown
            || pacingWindows < PacingNoticeWindows
        )
            return;
        var rig = VRRig.Instance;
        bool left = VRInput.OffHandLeft;
        var hand = rig != null ? rig.Hand(left) : null;
        if (hand == null)
            return;
        int shown = Mathf.RoundToInt(
            report.Hz / FramePacing.Divisor(report.Interval.P50, report.BudgetMs)
        );
        float fits = FramePacing.FittingRefresh(report.Gpu.P50);
        // At the slider's 0.5 floor there is no lower Render scale to point at.
        bool canLower = RenderFixesFeature.RenderScale.Value > 0.5f + 0.001f;
        bool refresh = fits > 0f && fits < report.Hz;
        string advice = (canLower, refresh) switch
        {
            (true, true) => System.FormattableString.Invariant(
                $". Lower Render scale in the VR tab and restart, or set the headset to {fits:0} Hz"
            ),
            (true, false) => ". Lower Render scale in the VR tab and restart",
            (false, true) => System.FormattableString.Invariant(
                $". Set the headset to {fits:0} Hz"
            ),
            _ => "",
        };
        // Inform shows nothing while a refusal is up at this hand or the rate gate says no; try the next window then (#323).
        pacingNoticeShown = Affordance.Inform(
            left,
            hand.position,
            DenyReason.HappenedHere,
            DenyHint.Wrist(),
            System.FormattableString.Invariant(
                $"{shown} of {report.Hz:0} Hz: GPU too slow{advice}"
            ),
            forceText: true
        );
    }

    private static string PacingLine(in FrameClock.Report r, PacingVerdict verdict)
    {
        if (verdict == PacingVerdict.OnRate)
            return System.FormattableString.Invariant($"frames at the headset's {r.Hz:0} Hz");
        int divisor = FramePacing.Divisor(r.Interval.P50, r.BudgetMs);
        string head = System.FormattableString.Invariant(
            $"the runtime shows {r.Hz / divisor:0} of {r.Hz:0} Hz and reprojects the rest (frame p50 {r.Interval.P50:0.00} ms, budget {r.BudgetMs:0.00} ms); this is runtime throttling, not a cap: the game's FPS cap and VSync are off"
        );
        if (verdict == PacingVerdict.NotGpu)
            return head
                + (
                    r.Gpu.Empty
                        ? "; no GPU time reported, so the cause is unknown"
                        : System.FormattableString.Invariant(
                            $"; the GPU fits (p95 {r.Gpu.P95:0.00} ms), so the CPU (main/render p95 {(r.CpuMain.Empty ? "n/a" : $"{r.CpuMain.P95:0.00}/{r.CpuRender.P95:0.00} ms")}) or the runtime holds it"
                        )
                );
        float fits = FramePacing.FittingRefresh(r.Gpu.P50);
        string advice =
            fits > 0f && fits < r.Hz
                ? System.FormattableString.Invariant(
                    $"the GPU keeps up with {fits:0} Hz: set the headset's refresh rate to it, or lower the runtime's resolution or Render.RenderScale"
                )
                : "lower the runtime's resolution or Render.RenderScale";
        string apiAdvice = XRBootstrapDriver.ApiAdvice(SystemInfo.graphicsDeviceType, out _);
        return head
            + System.FormattableString.Invariant(
                $"; the GPU needs p50/p95 {r.Gpu.P50:0.00}/{r.Gpu.P95:0.00} ms of it at render scale {CurrentScale:0.00}; {advice}"
            )
            + (apiAdvice != null ? "; " + apiAdvice : "");
    }

    /// <summary>Headset camera: no TAA (temporal smearing), post AA from the setting.</summary>
    private void BindCamera()
    {
        var main = MainCamera.instance;
        if (main == boundMain && (main == null || boundCameraData != null))
        {
            if (boundCameraData != null)
                boundCameraData.antialiasing = ToMode(RenderFixesFeature.Antialiasing.Value);
            return;
        }
        UnbindCamera();
        boundMain = main;
        if (main == null || !main.TryGetComponent(out Camera cam))
            return;
        boundCameraData = cam.GetUniversalAdditionalCameraData();
        savedAntialiasing = boundCameraData.antialiasing;
        boundCameraData.antialiasing = ToMode(RenderFixesFeature.Antialiasing.Value);
    }

    private void UnbindCamera()
    {
        if (boundCameraData != null)
            boundCameraData.antialiasing = savedAntialiasing;
        boundMain = null;
        boundCameraData = null;
    }

    private static AntialiasingMode ToMode(VRAntialiasing aa) =>
        aa switch
        {
            VRAntialiasing.FXAA => AntialiasingMode.FastApproximateAntialiasing,
            VRAntialiasing.SMAA => AntialiasingMode.SubpixelMorphologicalAntiAliasing,
            _ => AntialiasingMode.None,
        };
}
