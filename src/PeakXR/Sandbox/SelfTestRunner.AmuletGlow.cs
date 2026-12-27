using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Peak;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.508b-amulet-glow-shimmer</c> (#436, an amulet's glow switching on and off): reads both eyes on what plays on
/// the level's amulet statue, with the head still and then turning, as shipped, with <c>Render.SharedEyeCulling</c> off
/// and with the resident drawer's GPU occlusion culling off. The statue (AmuletSpawner_*) always shows its flames on
/// GD/FireParticle, whose distortion noise is keyed to the eye (FireSmall_Belltower, _Distortion 0.4), and its ghost-fire
/// glow. AmuletGlow and AmuletGlow2 are a burst played when an amulet is activated, so they are read only while they
/// play, and no amulet is spawned: at rest it draws no glow. Each renderer is logged with its shader and whether the
/// inventory marks it eye-keyed.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string AmuletGlowId = "vr.508b-amulet-glow-shimmer";

    /// <summary>Eye reads per phase (head still, head turning 10 degrees a second).</summary>
    const int GlowReads = 48;

    /// <summary>A grid pixel is the glow's when switching the glow off moves its luma by more than this.</summary>
    const float GlowMaskStep = 6f;

    /// <summary>Stands before the statue the step warps to before it gives up.</summary>
    const int GlowStandTries = 4;

    /// <summary>Room (m) round a flame's origin: the mask box's margin, and how near it a sight line may end.</summary>
    const float FireRoom = 0.5f;

    /// <summary>Shaders the eye-diff inventory (2026-12-21) found keyed to the eye position or the screen (HIGH and
    /// MEDIUM, plus SmokeParticle, see <see cref="EyeKeyed"/>): their pattern differs per eye and moves with the head.</summary>
    static readonly string[] EyeKeyedShaders =
    {
        "GD/FireParticle",
        "SmokeParticle",
        "GD/SphereFog",
        "Screenspace",
        "Scouts/UI",
        "GD/ScreenVFX",
        "GD/UIScreenMesh",
    };

    IEnumerator AmuletGlowStep()
    {
        if (filter == null || !filter.Matches(AmuletGlowId))
        {
            stepSkip =
                $"runs only when chosen by name ({SelfTestFeature.OnlyFlag} ...,{AmuletGlowId}): it takes a minute and a half";
            yield break;
        }
        if (!EyesReady(out var cam, out var display))
            yield break;
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        var rig = VRRig.Instance;
        var c = Character.localCharacter;
        if (urp == null || c == null || !RenderFixesFeature.SharedEyeCulling.Value)
        {
            SetupSkip("no URP asset or local character, or Render.SharedEyeCulling off");
            yield break;
        }
        bool occlusion = urp.gpuResidentDrawerEnableOcclusionCullingInCameras;
        OnRestore(() =>
        {
            RenderFixesFeature.SharedEyeCulling.Value = true;
            urp.gpuResidentDrawerEnableOcclusionCullingInCameras = occlusion;
            if (warpedForProp)
            {
                warpedForProp = false;
                WarpToSpawn(Character.localCharacter);
            }
        });
        string avatar = HideAvatarFromReads();
        var fails = new List<string>();
        var notes = new List<string> { avatar };

        // Every amulet prefab's renderers, for the log only.
        foreach (var item in SandboxActions.Items)
        {
            if (item == null || item.GetComponentInChildren<AmuletBase>(true) == null)
                continue;
            Plugin.Log.LogInfo(
                $"[selftest] {AmuletGlowId}: inventory {item.name}: {GlowInventory(item.gameObject)}"
            );
        }
        // The player saw "that funny totem" with a shimmer round it.
        var statue = Nearest<PropSpawner_AmuletStatues>(
            c.Center,
            s => s.transform.childCount > 0 && s.transform.GetChild(0).gameObject.activeInHierarchy
        );
        if (statue == null)
        {
            stepSkip = "no amulet statue (PropSpawner_AmuletStatues) in this level";
            yield break;
        }
        var root = statue.transform.GetChild(0).gameObject;
        Plugin.Log.LogInfo(
            $"[selftest] {AmuletGlowId}: inventory statue {root.name} at {root.transform.position}: {GlowInventory(root)}"
        );
        // By the origins of what plays: particle bounds are the world's origin or 31-61 m wide, and the statue's meshes
        // make a box some 15 m wide, which put the stand 12.7 m out in the air over a slope.
        var fires = new List<Vector3>();
        foreach (var ps in root.GetComponentsInChildren<ParticleSystem>())
            if (ps.isPlaying)
                fires.Add(ps.transform.position);
        if (fires.Count == 0)
        {
            SetupSkip($"statue {root.name}: no particle system is playing");
            yield break;
        }
        var box = new Bounds(fires[0], Vector3.zero);
        foreach (var at in fires)
            box.Encapsulate(at);
        // Room for the flames, 0.5 m a side.
        box.Expand(2f * FireRoom);
        var stands = StandsBefore(box, fires, rig.Head.position.y - Feet(c).y, out string why);
        bool placed = false;
        for (int i = 0; i < stands.Count && i < GlowStandTries && !placed; i++)
        {
            yield return WarpTo(stands[i]);
            yield return TurnToward(box.center, "amulet statue");
            // A ray that starts inside a concave mesh reports nothing, so the landing decides (#54).
            float rise = Feet(c).y - stands[i].y;
            string problem =
                Mathf.Abs(rise) > 0.3f
                    ? F($"landed {rise:0.00} m off its ground")
                    : ViewProblem(rig.Head.position, rig.Head.forward, box, fires, out _);
            placed = problem == null;
            if (!placed)
                why += F($"; stand {i + 1} at {stands[i]}: {problem}");
        }
        if (!placed)
        {
            SetupSkip(
                F(
                    $"no stand with a view of statue {root.name}, its flames round {box.center}: {why}"
                )
            );
            yield break;
        }
        yield return EyesSettled();
        if (!stepOk)
            yield break;
        yield return GlowTarget(cam, display, "statue " + root.name, root, box, fails, notes);
        Conclude(fails, notes);
    }

    /// <summary>Open ground round <paramref name="box"/> with a view of the flames, every 30 degrees in four rings: a
    /// statue sits on a slope with any yaw, so no one side is sure to have ground. Those that see the most of
    /// <paramref name="fires"/> come first, then those that look straightest at it. <paramref name="why"/> counts what was turned down.</summary>
    static List<Vector3> StandsBefore(
        Bounds box,
        List<Vector3> fires,
        float eyeHeight,
        out string why
    )
    {
        var found = new List<(Vector3 At, int Seen, float Off)>();
        int bare = 0,
            rough = 0,
            blind = 0;
        string last = "";
        // Clear of the box at any turn: a corner behind the eye empties the mask.
        float near = new Vector2(box.extents.x, box.extents.z).magnitude + 1.5f;
        for (int ring = 0; ring < 4; ring++)
        for (int yaw = 0; yaw < 360; yaw += 30)
        {
            var ahead = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            var over = box.center - ahead * (near + ring) + Vector3.up * 2f;
            // 6 m under the middle: from 6 m out, 30 degrees up reaches the middle from ground 5 m under it.
            if (!Terrain(over, Vector3.down, 8f, out var ground))
                bare++;
            else if (OpenProblem(ground) is { } uneven)
            {
                rough++;
                last = "; last: " + uneven;
            }
            else if (
                ViewProblem(
                    ground.point + Vector3.up * eyeHeight,
                    ahead,
                    box,
                    fires,
                    out int seen
                ) is
                { } unseen
            )
            {
                blind++;
                last = "; last: " + unseen;
            }
            else
                found.Add(
                    (
                        ground.point,
                        seen,
                        Vector3.Angle(ahead, box.center - ground.point - Vector3.up * eyeHeight)
                    )
                );
        }
        why =
            $"{found.Count} stands found, {bare} spots without ground, {rough} not flat and open, {blind} without a view{last}";
        // The nearest ring looked down on the flames at 33-38 degrees once the head had settled.
        return found
            .OrderByDescending(s => s.Seen)
            .ThenBy(s => s.Off)
            .Select(s => s.At)
            .ToList();
    }

    /// <summary>Why <paramref name="eye"/>, looking along <paramref name="look"/>, has no view of the flames, or null.
    /// The statue's own stone hides them too: from behind it nothing would be read. <paramref name="seen"/> counts the
    /// origins in sight.</summary>
    static string ViewProblem(
        Vector3 eye,
        Vector3 look,
        Bounds box,
        List<Vector3> fires,
        out int seen
    )
    {
        seen = 0;
        float off = Vector3.Angle(look, box.center - eye);
        if (off > 30f)
            return F($"{off:0} degrees off the look (limit 30) from {eye}");
        string blocker = null;
        foreach (var fire in fires)
        {
            var to = fire - eye;
            if (Terrain(eye, to.normalized, to.magnitude - FireRoom, out var hit))
                blocker = F($"{hit.collider.name} in the way at {hit.distance:0.0} m from {eye}");
            else
                seen++;
        }
        return seen > 0 ? null : blocker;
    }

    /// <summary>Reads one target in each variant and judges it, inside <paramref name="box"/> (world). Only particle
    /// systems that draw now count: glow is AmuletGlow*'s, a burst that is mostly not playing; fire is every other (the
    /// statue's two flames and its ghost-fire glow).</summary>
    IEnumerator GlowTarget(
        Camera cam,
        UnityEngine.XR.XRDisplaySubsystem display,
        string name,
        GameObject root,
        Bounds box,
        List<string> fails,
        List<string> notes
    )
    {
        var glow = new List<Renderer>();
        var fire = new List<Renderer>();
        foreach (var r in root.GetComponentsInChildren<ParticleSystemRenderer>())
        {
            var ps = r.GetComponent<ParticleSystem>();
            if (r.enabled && ps.isPlaying && ps.particleCount > 0)
                (InGlow(r.transform) ? glow : fire).Add(r);
        }
        if (glow.Count == 0 && fire.Count == 0)
        {
            SetupSkip($"{name}: no particle system is drawing");
            yield break;
        }
        if (glow.Count == 0)
            notes.Add(
                $"{name}: AmuletGlow is a burst played when an amulet is activated, not playing now: nothing to read"
            );
        var urp = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
        bool occlusion = urp.gpuResidentDrawerEnableOcclusionCullingInCameras;
        var variants = new List<(string Name, Action Apply)>
        {
            ("shipped", null),
            ("shared-cull-off", () => RenderFixesFeature.SharedEyeCulling.Value = false),
        };
        // The game turns it off itself on integrated graphics (IntegratedGraphicsHelper.cs:51).
        if (occlusion)
            variants.Add(
                (
                    "occlusion-off",
                    () => urp.gpuResidentDrawerEnableOcclusionCullingInCameras = false
                )
            );
        else
            notes.Add($"{name}: GPU occlusion culling already off, so no occlusion-off variant");
        var regions = new (string Region, List<Renderer> Parts)[]
        {
            ("glow", glow),
            ("fire", fire),
        };
        foreach (var (region, parts) in regions)
        {
            if (parts.Count == 0)
                continue;
            // The limits were written for a steady glow: a flame's own flicker may pass them, so its red names no cause.
            bool flames = region == "fire";
            const string Uncalibrated =
                "live flames were never calibrated here: compare the variants before naming a cause";
            float shippedRatio = 0f;
            bool shippedShimmers = false;
            string calmer = null;
            var keyed = new List<string>();
            foreach (var r in parts)
                if (EyeKeyed(r.sharedMaterial))
                    keyed.Add($"{r.name} [{r.sharedMaterial.shader.name}]");
            string keyedNote =
                keyed.Count > 0
                    ? $"; it draws with shaders the eye-diff inventory keys to the eye ({string.Join(", ", keyed)}): their pattern differs per eye and moves with the head (that class is fixed elsewhere)"
                    : "";
            foreach (var v in variants)
            {
                RenderFixesFeature.SharedEyeCulling.Value = true;
                urp.gpuResidentDrawerEnableOcclusionCullingInCameras = occlusion;
                v.Apply?.Invoke();
                yield return Wait(0.5f);
                var m = new GlowMeasure();
                yield return GlowReadsFor(
                    cam,
                    display,
                    parts,
                    box,
                    m,
                    $"{SafeTag(name)}-{region}-{v.Name}"
                );
                if (m.Problem != null)
                {
                    SetupSkip($"{name} {region} {v.Name}: {m.Problem}");
                    yield break;
                }
                float ratio = m.Control > 1e-3f ? m.Shimmer / m.Control : 0f;
                string line = F(
                    $"{name} {region} {v.Name}: mask L {m.MaskL} R {m.MaskR} px, glow luma median L {Median(m.StillL):0.0} R {Median(m.StillR):0.0}, dropouts L {m.DropL} R {m.DropR} (under half the median, back within 6 reads), L/R off 0.7-1.4 on {m.RatioOff} of {GlowReads} still reads, shimmer {m.Shimmer:0.000} against control {m.Control:0.000} ({ratio:0.0}x), turning: box L/R {m.TurnRatioMin:0.00}-{m.TurnRatioMax:0.00}, box dropouts L {m.TurnDropL} R {m.TurnDropR}; renderers visible {m.Visible} of {2 * GlowReads} reads; {m.Reads} reads in {m.Seconds:0.0} s"
                );
                PerfLog("amulet-glow " + line);
                notes.Add(line);
                if (v.Name == "shipped")
                {
                    shippedRatio = ratio;
                    shippedShimmers = ratio > 3f;
                    if (m.DropL + m.DropR > 0)
                        fails.Add(
                            F(
                                $"{name} {region}: the {(flames ? "flames" : "glow")} dropped under half {(flames ? "their" : "its")} median and came back {m.DropL + m.DropR} times with the head still ({(flames ? Uncalibrated : "#436 reproduced; read the variants for the cause")}){keyedNote}"
                            )
                        );
                    if (m.RatioOff > 2)
                        fails.Add(
                            F(
                                $"{name} {region}: the eyes disagree on the {(flames ? "flames" : "glow")} (L/R outside 0.7-1.4) on {m.RatioOff} still reads ({(flames ? Uncalibrated : "#436: one eye culls or draws it differently")}){keyedNote}"
                            )
                        );
                }
                else if (shippedShimmers && ratio <= 3f)
                    calmer = F($"{v.Name} ({ratio:0.0}x)");
            }
            // A flame flickers by itself: over 8 runs 1.1-4.4x as shipped and 2.1-4.7x with the shared culling off, so one
            // read of each names no cause. The dropouts and the eyes' agreement above still judge the flames.
            if (shippedShimmers && calmer != null && flames)
                notes.Add(
                    F(
                        $"{name} {region}: shimmers {shippedRatio:0.0}x the rest of the picture as shipped and stays under 3x with {calmer}: a flame's own flicker spreads as far in either{keyedNote}"
                    )
                );
            else if (shippedShimmers && calmer != null)
                fails.Add(
                    F(
                        $"{name} {region}: shimmers {shippedRatio:0.0}x the rest of the picture as shipped and stays under 3x with {calmer}: {(calmer.StartsWith("shared", StringComparison.Ordinal) ? "the shared eye culling (EyeCulling)" : "the resident drawer's GPU occlusion culling")} causes it (#436 hypothesis {(calmer.StartsWith("shared", StringComparison.Ordinal) ? "2" : "3")}){keyedNote}"
                    )
                );
            else if (shippedShimmers)
                notes.Add(
                    F(
                        $"{name} {region} shimmers {shippedRatio:0.0}x the rest in every variant: not the culling; authored{(flames ? " (a flame flickers by itself)" : "")}, or a shader keyed to the eye{keyedNote}"
                    )
                );
        }
        RenderFixesFeature.SharedEyeCulling.Value = true;
        urp.gpuResidentDrawerEnableOcclusionCullingInCameras = occlusion;
    }

    sealed class GlowMeasure
    {
        public string Problem;
        public int MaskL,
            MaskR,
            DropL,
            DropR,
            RatioOff,
            TurnDropL,
            TurnDropR,
            Visible,
            Reads;
        public float Shimmer,
            Control,
            Seconds,
            TurnRatioMin = float.MaxValue,
            TurnRatioMax;
        public readonly List<float> StillL = new(),
            StillR = new();
    }

    /// <summary>The mask from a read with the region's renderers on and one with them off, then
    /// <see cref="GlowReads"/> still reads (masked glow luma per eye, ShimmerScore on the first 16) and as many with
    /// the rig turning 10 degrees a second. Both stay inside <paramref name="box"/> (world), re-projected per read while
    /// turning: a live particle system's own bounds are tens of metres wide.</summary>
    IEnumerator GlowReadsFor(
        Camera cam,
        UnityEngine.XR.XRDisplaySubsystem display,
        List<Renderer> parts,
        Bounds box,
        GlowMeasure m,
        string shot
    )
    {
        var rig = VRRig.Instance;
        float began = Time.unscaledTime;
        var on = new EyeImages(2);
        yield return ReadEyes(cam, display, on);
        foreach (var r in parts)
            r.enabled = false;
        var off = new EyeImages(2);
        try
        {
            yield return ReadEyes(cam, display, off);
        }
        finally
        {
            foreach (var r in parts)
                if (r != null)
                    r.enabled = true;
        }
        if (ReadsProblem(on, off) is { } problem)
        {
            m.Problem = problem;
            yield break;
        }
        int w = on.Width / ShimmerLumaStep,
            h = on.Height / ShimmerLumaStep;
        var offL = EyeImageMatch.Luma(off.Pixels[0], on.Width, on.Height, ShimmerLumaStep);
        var offR = EyeImageMatch.Luma(off.Pixels[1], on.Width, on.Height, ShimmerLumaStep);
        var maskL = GlowMask(
            EyeImageMatch.Luma(on.Pixels[0], on.Width, on.Height, ShimmerLumaStep),
            offL
        );
        var maskR = GlowMask(
            EyeImageMatch.Luma(on.Pixels[1], on.Width, on.Height, ShimmerLumaStep),
            offR
        );
        // Only inside the box round the target: waves and clouds change elsewhere between the two reads.
        var corners = Corners(box);
        KeepInBox(maskL, EyeBox(on, 0, corners, out _), w);
        KeepInBox(maskR, EyeBox(on, 1, corners, out _), w);
        m.MaskL = Count(maskL);
        m.MaskR = Count(maskR);
        if (m.MaskL < 20 || m.MaskR < 20)
        {
            m.Problem =
                $"the region is empty: switching it off moved {m.MaskL} / {m.MaskR} grid pixels (left/right) by over {GlowMaskStep} luma";
            yield break;
        }
        SaveEye(on, $"shimmer-amulet-{shot}-first-left");
        var frames = new List<float[]>(ShimmerReads);
        for (int i = 0; i < GlowReads; i++)
        {
            var read = new EyeImages(2);
            yield return ReadEyes(cam, display, read);
            if (ReadsProblem(on, read) is { } bad)
            {
                m.Problem = bad;
                yield break;
            }
            var l = EyeImageMatch.Luma(read.Pixels[0], read.Width, read.Height, ShimmerLumaStep);
            var r = EyeImageMatch.Luma(read.Pixels[1], read.Width, read.Height, ShimmerLumaStep);
            m.StillL.Add(MaskedGain(l, offL, maskL));
            m.StillR.Add(MaskedGain(r, offR, maskR));
            if (frames.Count < ShimmerReads)
                frames.Add(l);
            m.Visible += AllVisible(parts) ? 1 : 0;
            m.Reads++;
        }
        m.DropL = ReproMeasures.Dropouts(m.StillL, 0.5f, 6);
        m.DropR = ReproMeasures.Dropouts(m.StillR, 0.5f, 6);
        m.RatioOff = ReproMeasures.RatioOutside(m.StillL, m.StillR, 0.7f, 1.4f, 1f);
        var wasted = ShimmerScore.Wasted(frames);
        (m.Shimmer, m.Control) = ShimmerScore.Flicker(wasted, maskL);
        SaveShimmerMap(wasted, w, h, $"shimmer-amulet-{shot}-map");

        // Turning: the box in each eye, through the matrices that read used.
        var boxL = new List<float>();
        var boxR = new List<float>();
        float turned = 0f;
        float last = Time.unscaledTime;
        try
        {
            for (int i = 0; i < GlowReads; i++)
            {
                float step = 10f * (Time.unscaledTime - last);
                last = Time.unscaledTime;
                rig.RotateYaw(step);
                turned += step;
                var read = new EyeImages(2);
                yield return ReadEyes(cam, display, read);
                if (ReadsProblem(on, read) is { } bad)
                {
                    m.Problem = bad;
                    yield break;
                }
                float bl = BoxLuma(read, 0, corners);
                float br = BoxLuma(read, 1, corners);
                boxL.Add(bl);
                boxR.Add(br);
                if (bl > 0f && br > 0f)
                {
                    m.TurnRatioMin = Mathf.Min(m.TurnRatioMin, bl / br);
                    m.TurnRatioMax = Mathf.Max(m.TurnRatioMax, bl / br);
                }
                m.Visible += AllVisible(parts) ? 1 : 0;
                m.Reads++;
            }
        }
        finally
        {
            rig.RotateYaw(-turned);
        }
        m.TurnDropL = ReproMeasures.Dropouts(boxL, 0.5f, 6);
        m.TurnDropR = ReproMeasures.Dropouts(boxR, 0.5f, 6);
        m.Seconds = Time.unscaledTime - began;
    }

    static bool[] GlowMask(float[] on, float[] off)
    {
        var mask = new bool[on.Length];
        for (int i = 0; i < on.Length; i++)
            mask[i] = Mathf.Abs(on[i] - off[i]) > GlowMaskStep;
        return mask;
    }

    /// <summary>Clears every grid pixel of <paramref name="mask"/> outside <paramref name="box"/> (image pixels).</summary>
    static void KeepInBox(bool[] mask, PixelBox box, int gridWidth)
    {
        for (int i = 0; i < mask.Length; i++)
        {
            int x = i % gridWidth * ShimmerLumaStep;
            int y = i / gridWidth * ShimmerLumaStep;
            if (x < box.X || y < box.Y || x >= box.X + box.Width || y >= box.Y + box.Height)
                mask[i] = false;
        }
    }

    static int Count(bool[] mask)
    {
        int n = 0;
        foreach (bool b in mask)
            n += b ? 1 : 0;
        return n;
    }

    /// <summary>The mean luma the glow adds over the off read, on its own pixels.</summary>
    static float MaskedGain(float[] read, float[] off, bool[] mask)
    {
        double sum = 0;
        int n = 0;
        for (int i = 0; i < read.Length; i++)
            if (mask[i])
            {
                sum += Mathf.Abs(read[i] - off[i]);
                n++;
            }
        return n > 0 ? (float)(sum / n) : 0f;
    }

    /// <summary>Mean luma of the box round <paramref name="corners"/> in one eye; 0 when it is behind the eye or empty.</summary>
    static float BoxLuma(EyeImages read, int eye, List<Vector3> corners)
    {
        var box = EyeBox(read, eye, corners, out _);
        if (box.Area <= 0)
            return 0f;
        var px = read.Pixels[eye];
        double sum = 0;
        for (int y = box.Y; y < box.Y + box.Height; y++)
        for (int x = box.X; x < box.X + box.Width; x++)
        {
            int i = (y * read.Width + x) * 4;
            sum += 0.299 * px[i] + 0.587 * px[i + 1] + 0.114 * px[i + 2];
        }
        return (float)(sum / box.Area);
    }

    static bool AllVisible(List<Renderer> parts)
    {
        foreach (var r in parts)
            if (r != null && !r.isVisible)
                return false;
        return true;
    }

    static List<Vector3> Corners(Bounds b)
    {
        var list = new List<Vector3>(8);
        for (int i = 0; i < 8; i++)
            list.Add(
                b.center
                    + Vector3.Scale(
                        b.extents,
                        new Vector3(
                            (i & 1) == 0 ? -1 : 1,
                            (i & 2) == 0 ? -1 : 1,
                            (i & 4) == 0 ? -1 : 1
                        )
                    )
            );
        return list;
    }

    static float Median(List<float> values)
    {
        if (values.Count == 0)
            return 0f;
        var sorted = values.ToArray();
        Array.Sort(sorted);
        return sorted[sorted.Length / 2];
    }

    static bool InGlow(Transform t)
    {
        for (; t != null; t = t.parent)
            if (t.name.StartsWith("AmuletGlow", StringComparison.Ordinal))
                return true;
        return false;
    }

    /// <summary>The material draws a pattern keyed to the eye, per the eye-diff inventory: its HIGH and MEDIUM shaders,
    /// SmokeParticle only with a non-zero <c>_Distortion</c>, W/Peak_* only with a non-zero <c>_ViewDirBlend</c>.</summary>
    static bool EyeKeyed(Material mat)
    {
        if (mat == null || mat.shader == null)
            return false;
        var shader = mat.shader.name;
        if (shader == "SmokeParticle")
            return mat.HasFloat("_Distortion") && mat.GetFloat("_Distortion") != 0f;
        if (shader.StartsWith("W/Peak_", StringComparison.Ordinal))
            return mat.HasFloat("_ViewDirBlend") && mat.GetFloat("_ViewDirBlend") != 0f;
        return Array.IndexOf(EyeKeyedShaders, shader) >= 0;
    }

    static string SafeTag(string name) => name.Replace(' ', '-');

    /// <summary>What "the glow" is: every renderer with its shader, queue, GPU-driven flag and whether the inventory
    /// marks the shader eye-keyed (W/Peak_* only with a non-zero _ViewDirBlend), every particle system and light,
    /// and any animator.</summary>
    static string GlowInventory(GameObject root)
    {
        var sb = new StringBuilder();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            var mat = r.sharedMaterial;
            var shader = mat != null && mat.shader != null ? mat.shader.name : "none";
            bool keyed = EyeKeyed(mat);
            string distortion =
                mat != null && mat.HasFloat("_Distortion")
                    ? F($" distortion {mat.GetFloat("_Distortion"):0.##}")
                    : "";
            sb.Append(
                F(
                    $"{r.name} {r.GetType().Name} '{(mat != null ? mat.name : "none")}' [{shader}] queue {(mat != null ? mat.renderQueue : 0)} gpu-driven {ResidentDrawer.Allowed(r)?.ToString() ?? "unknown"} active {r.gameObject.activeInHierarchy}{distortion}{(keyed ? " EYE-KEYED" : "")}; "
                )
            );
        }
        foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
            sb.Append(
                F(
                    $"particles {ps.name} playing {ps.isPlaying} {ps.main.simulationSpace} loop {ps.main.loop}; "
                )
            );
        foreach (var light in root.GetComponentsInChildren<Light>(true))
            sb.Append(F($"light {light.name} {light.intensity:0.##} enabled {light.enabled}; "));
        foreach (var anim in root.GetComponentsInChildren<Animator>(true))
            sb.Append($"animator {anim.name}; ");
        return sb.ToString();
    }
}
