using System.Collections.Generic;
using System.Text;
using PeakXR.Core;
using UnityEngine;
using UnityEngine.UI.ProceduralImage;

namespace PeakXR.UI.Menu;

/// <summary>
/// The boot splash in the loading space. The headset eye stands where the splash camera stood, looking its way;
/// the game's logos float at the canvas's own distance and the splash's particle systems play live around the
/// player over the logos as on the monitor (<see cref="DrawOrder.SplashParticles"/>), their start colours capped
/// (<see cref="LoadingLooks.ParticleCap"/>) so the white flash stays soft. The void takes the colour the middle of
/// the flat splash showed: the camera's clear colour with the hidden full-screen fills (<see cref="ScreenBacking"/>)
/// composited over it as the Animator fades them, capped and eased so a flash never lands in one frame. The logos
/// keep their own colours: the void matches what flat drew behind them, and a black logo on a black screen is meant
/// to be unseen (the merge's black hand, #421).
/// </summary>
internal sealed class LoadingSplash
{
    private const float MinDistance = 2f;
    private const float MaxDistance = 6f;
    private const float EaseSeconds = 0.15f;

    // Logo Combine's burst is over by about 4 s into the clip: log the start colours again after it, so the run
    // shows whether the cap held.
    private const float AfterBurstSeconds = 4.2f;

    private readonly ScreenBacking backing;
    private readonly List<CanvasGroup> groups = new();
    private readonly List<bool> active = new();
    private readonly List<bool> tints = new();
    private readonly List<ParticleSystem> systems = new();
    private readonly List<ParticleSystem.MinMaxGradient> startColors = new();
    private readonly List<bool> capped = new();
    private readonly List<ParticleSystemRenderer> sorted = new();
    private readonly List<int> sortOrders = new();
    private readonly List<ParticleSystem> scratch = new();
    private float adoptTime;
    private bool distanceLogged;
    private bool afterBurstLogged = true;
    private bool recapLogged;

    public LoadingSplash(ScreenBacking backing)
    {
        this.backing = backing;
    }

    /// <summary>Particle systems found in the splash scene at adopt (self-test).</summary>
    internal int ParticleSystems => systems.Count;

    /// <summary>Puts the eye where the splash camera stands, looking its way: <paramref name="origin"/> turns and moves
    /// so the tracked head (<paramref name="head"/>, <paramref name="headYaw"/>, tracking space) lands on the camera.
    /// Head tracking carries on and the space never moves on its own. The camera's pitch is ignored.</summary>
    public static void Align(Camera splashCam, Transform origin, Vector3 head, float headYaw)
    {
        var t = splashCam.transform;
        var r = Quaternion.Euler(0f, t.eulerAngles.y - headYaw, 0f);
        origin.SetPositionAndRotation(t.position - r * head, r);
        Plugin.Log.LogInfo(
            $"[ui.menu] splash: the eye stands at '{splashCam.name}' {t.position}, yaw {t.eulerAngles.y:0}, "
                + $"its pitch {Mathf.DeltaAngle(0f, t.eulerAngles.x):0} ignored, fov {splashCam.fieldOfView:0}"
        );
    }

    /// <summary>The canvas where the splash camera saw it: straight ahead at its plane distance (clamped to a
    /// comfortable 2-6 m), as wide as the flat view was there. False once the splash camera is gone.</summary>
    public bool Place(
        Camera splashCam,
        Canvas canvas,
        out Vector3 position,
        out Quaternion rotation,
        out float width
    )
    {
        if (splashCam == null)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            width = 0f;
            return false;
        }
        var t = splashCam.transform;
        var rect = ((RectTransform)canvas.transform).rect;
        var d = Mathf.Clamp(canvas.planeDistance, MinDistance, MaxDistance);
        rotation = Quaternion.Euler(0f, t.eulerAngles.y, 0f);
        position = t.position + rotation * new Vector3(0f, 0f, d);
        width =
            rect.height > 0f
                ? LoadingLooks.ScreenWidth(d, splashCam.fieldOfView, rect.width / rect.height)
                : 0f;
        if (!distanceLogged)
        {
            distanceLogged = true;
            Plugin.Log.LogInfo(
                $"[ui.menu] splash canvas plane distance {canvas.planeDistance:0.00} m, shown at {d:0.00} m, "
                    + $"{width:0.00} m wide, layer {LayerMask.LayerToName(canvas.gameObject.layer)}"
            );
        }
        return true;
    }

    /// <summary>A new splash screen: logs what the void and particles start from (the run log answers the open
    /// questions on the issue), caches each hidden fill's canvas group and caps the particle start colours.</summary>
    public void Adopt(Camera splashCam)
    {
        Undo();
        adoptTime = Time.unscaledTime;
        afterBurstLogged = false;
        recapLogged = false;
        var log = new StringBuilder();
        var bg = splashCam.backgroundColor;
        log.Append(
            $"[ui.menu] splash camera clear {splashCam.clearFlags} {Rgb(bg)}, mask 0x{splashCam.cullingMask:X8}; hidden fills:"
        );
        var hidden = backing.Hidden;
        for (int i = 0; i < hidden.Count; i++)
        {
            var g = hidden[i];
            // shortcut: nearest CanvasGroup only, walk all parents if the log shows nested groups
            // (true: two of the splash fills start inactive).
            var group = g != null ? g.GetComponentInParent<CanvasGroup>(true) : null;
            groups.Add(group);
            active.Add(g != null && g.isActiveAndEnabled);
            // The vignette ring (Canvas/Fade, a ProceduralImage with a border, ProceduralImage.cs:36) only darkens
            // the flat screen's edges: the middle the void stands for shows what is behind it (#421).
            var rect = g != null ? g.rectTransform.rect : default;
            tints.Add(
                g is not ProceduralImage p
                    || LoadingPalette.TintsCentre(p.BorderWidth, rect.width, rect.height)
            );
            if (g != null)
                log.Append(
                    $"\n  {g.name} sibling {g.transform.GetSiblingIndex()} {Rgb(g.color)} a {g.color.a:0.00}"
                        + $"{(group != null ? $" group '{group.name}' {group.alpha:0.00}" : "")}"
                        + $"{(g.isActiveAndEnabled ? "" : " inactive")}"
                        + (tints[i] ? "" : " (edge ring, not in the void)")
                );
        }
        Plugin.Log.LogInfo(log.ToString());
        ScanParticles(splashCam);
    }

    /// <summary>Every particle system in the splash scene, found by type (names are the game's to change), logged
    /// once and capped. Shown live: the loading camera draws what the splash camera drew.</summary>
    private void ScanParticles(Camera splashCam)
    {
        var view = splashCam.transform;
        var log = new StringBuilder("[ui.menu] splash particles:");
        foreach (var root in splashCam.gameObject.scene.GetRootGameObjects())
        {
            root.GetComponentsInChildren(true, scratch);
            foreach (var ps in scratch)
            {
                var main = ps.main;
                var start = main.startColor;
                systems.Add(ps);
                startColors.Add(start);
                var renderer = ps.GetComponent<ParticleSystemRenderer>();
                var mat = renderer != null ? renderer.sharedMaterial : null;
                if (renderer != null)
                {
                    sorted.Add(renderer);
                    sortOrders.Add(renderer.sortingOrder);
                    renderer.sortingOrder = DrawOrder.SplashParticles(renderer.sortingOrder);
                }
                log.Append(
                        $"\n  '{ps.name}' layer {LayerMask.LayerToName(ps.gameObject.layer)} "
                            + $"at {view.InverseTransformPoint(ps.transform.position)} in camera space, "
                            + $"{main.simulationSpace}, max {main.maxParticles}, "
                    )
                    .Append(
                        mat != null
                            ? $"material '{mat.name}' shader '{mat.shader.name}'"
                            : "no material"
                    )
                    .Append(MaterialTint(mat))
                    .Append($", start {Describe(start)}");
                var cap =
                    start.mode
                    is ParticleSystemGradientMode.Color
                        or ParticleSystemGradientMode.TwoColors;
                capped.Add(cap);
                if (cap)
                {
                    var c = Capped(start);
                    main.startColor = c;
                    log.Append($" -> {Describe(c)}");
                }
                else
                    log.Append(" (not capped)");
            }
        }
        scratch.Clear();
        Plugin.Log.LogInfo(log.ToString());
    }

    /// <summary>Each frame while the splash shows: the composited, capped and eased void, first-active logs, the
    /// one-way ink release and the particle cap held against the Animator. Allocation-free except the logs.</summary>
    public void Tick(Camera splashCam, Camera cam, float dt)
    {
        if (splashCam == null)
            return;
        var c =
            splashCam.clearFlags == CameraClearFlags.SolidColor
                ? Of(splashCam.backgroundColor)
                : new Rgba(0f, 0f, 0f);
        var hidden = backing.Hidden;
        var n = Mathf.Min(hidden.Count, groups.Count);
        for (int i = 0; i < n; i++)
        {
            var g = hidden[i];
            if (g == null || !g.isActiveAndEnabled || !tints[i])
                continue;
            if (!active[i])
            {
                active[i] = true;
                Plugin.Log.LogInfo(
                    $"[ui.menu] splash fill '{g.name}' active at frame {Time.frameCount}, "
                        + $"{Time.unscaledTime - adoptTime:0.00} s in, {Rgb(g.color)} a {g.color.a:0.00}"
                );
            }
            var group = groups[i];
            var gc = g.color;
            c = LoadingLooks.Over(c, Of(gc), gc.a * (group != null ? group.alpha : 1f));
        }
        var target = LoadingLooks.CapBrightness(c, LoadingLooks.VoidCap);
        var eased = Color.Lerp(
            cam.backgroundColor,
            new Color(target.R, target.G, target.B, 1f),
            ExpSmooth.Factor(1f / EaseSeconds, dt)
        );
        cam.backgroundColor = eased;
        HoldCap();
        if (!afterBurstLogged && Time.unscaledTime - adoptTime > AfterBurstSeconds)
        {
            afterBurstLogged = true;
            LogStartColors();
        }
    }

    /// <summary>Re-caps a start colour the Animator raised again (logged the first time).</summary>
    private void HoldCap()
    {
        for (int i = 0; i < systems.Count; i++)
        {
            var ps = systems[i];
            if (ps == null || !capped[i])
                continue;
            var main = ps.main;
            var start = main.startColor;
            if (!OverCap(start))
                continue;
            main.startColor = Capped(start);
            if (!recapLogged)
            {
                recapLogged = true;
                Plugin.Log.LogInfo(
                    $"[ui.menu] splash particle '{ps.name}' start colour raised again to {Describe(start)}: re-capped each frame"
                );
            }
        }
    }

    private void LogStartColors()
    {
        var log = new StringBuilder("[ui.menu] splash particle start colours after the burst:");
        foreach (var ps in systems)
            if (ps != null)
                log.Append($"\n  '{ps.name}' {Describe(ps.main.startColor)}");
        Plugin.Log.LogInfo(log.ToString());
    }

    /// <summary>Gives the particle systems their own start colours back.</summary>
    public void Undo()
    {
        for (int i = 0; i < systems.Count; i++)
            if (systems[i] != null)
            {
                var main = systems[i].main;
                main.startColor = startColors[i];
            }
        for (int i = 0; i < sorted.Count; i++)
            if (sorted[i] != null)
                sorted[i].sortingOrder = sortOrders[i];
        sorted.Clear();
        sortOrders.Clear();
        systems.Clear();
        startColors.Clear();
        capped.Clear();
        groups.Clear();
        active.Clear();
        tints.Clear();
    }

    private static bool OverCap(ParticleSystem.MinMaxGradient g) =>
        g.mode switch
        {
            ParticleSystemGradientMode.Color => Max(g.color) > LoadingLooks.ParticleCap + 1e-3f,
            ParticleSystemGradientMode.TwoColors => Max(g.colorMin)
                > LoadingLooks.ParticleCap + 1e-3f
                || Max(g.colorMax) > LoadingLooks.ParticleCap + 1e-3f,
            _ => false,
        };

    private static ParticleSystem.MinMaxGradient Capped(ParticleSystem.MinMaxGradient g) =>
        g.mode switch
        {
            ParticleSystemGradientMode.Color => new ParticleSystem.MinMaxGradient(Cap(g.color)),
            ParticleSystemGradientMode.TwoColors => new ParticleSystem.MinMaxGradient(
                Cap(g.colorMin),
                Cap(g.colorMax)
            ),
            _ => g,
        };

    private static Color Cap(Color c)
    {
        var r = LoadingLooks.CapBrightness(new Rgba(c.r, c.g, c.b, c.a), LoadingLooks.ParticleCap);
        return new Color(r.R, r.G, r.B, r.A);
    }

    private static float Max(Color c) => Mathf.Max(c.r, Mathf.Max(c.g, c.b));

    private static Rgba Of(Color c) => new(c.r, c.g, c.b, c.a);

    private static string Rgb(Color c) => $"({c.r:0.00}, {c.g:0.00}, {c.b:0.00})";

    private static string Describe(ParticleSystem.MinMaxGradient g) =>
        g.mode switch
        {
            ParticleSystemGradientMode.Color => $"{g.mode} {Rgb(g.color)} a {g.color.a:0.00}",
            ParticleSystemGradientMode.TwoColors =>
                $"{g.mode} {Rgb(g.colorMin)}..{Rgb(g.colorMax)}",
            _ => g.mode.ToString(),
        };

    /// <summary>The material's own tint: an HDR tint above 1 would get past the start-colour cap.</summary>
    private static string MaterialTint(Material mat)
    {
        if (mat == null)
            return "";
        foreach (var property in TintProperties)
            if (mat.HasProperty(property))
            {
                var c = mat.GetColor(property);
                return $" {property} {Rgb(c)} a {c.a:0.00}";
            }
        return "";
    }

    private static readonly string[] TintProperties = { "_Color", "_TintColor", "_BaseColor" };
}
