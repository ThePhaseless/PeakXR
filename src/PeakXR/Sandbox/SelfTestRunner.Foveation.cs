using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.530-foveation-state</c>: logs the foveation state and checks that the opaque draws get the shading rate image.
/// <c>vr.531-foveation-picture</c>: reads the eyes' own pixels to prove that the picture is coarse where it should be and
/// sharp where the eyes look.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.530: waits for <see cref="FoveationDriver"/> to apply, then checks that Unity's own foveation path is off
    /// (URP's caps are None) and, with foveation on, that opaque draws keep getting PeakXR's image.
    /// </summary>
    IEnumerator FoveationStateCheck()
    {
        yield return WaitFor(
            () =>
                FoveationDriver.Applied
                && (
                    FoveationDriver.SetLevel > 0f
                    || FoveationDriver.Mode is FoveationMode.Off or FoveationMode.Unsupported
                ),
            5f
        );
        if (!FoveationDriver.Applied)
        {
            Fail("foveation driver never applied");
            yield break;
        }
        Note(FoveationDriver.Report());
        if (XRSystem.foveatedRenderingCaps != FoveatedRenderingCaps.None)
        {
            Fail(
                F(
                    $"URP foveation caps {XRSystem.foveatedRenderingCaps}, expected None: Unity's own path would run beside PeakXR's"
                )
            );
            yield break;
        }
        var mode = FoveationDriver.Mode;
        if (mode is FoveationMode.Off or FoveationMode.Unsupported)
        {
            stepSkip = $"{mode}: {FoveationDriver.Why}";
            yield break;
        }
        int draws = FoveationImage.Draws;
        yield return Frames(5);
        if (FoveationImage.Draws == draws)
            Fail("no opaque draw got the shading rate image");
    }

    /// <summary>Tangent of 33 degrees: past the 28 degree edge of the 2x2 ring at level 1, half a cell, the eye's offset
    /// and a tile included, so every coarse cell is in 4x4 blocks; under the 35 degrees <see cref="EyeGaze"/> clamps to.
    /// Radii (<see cref="ShadingRateMap.Radii"/>) tuned past 28 degrees at level 1 need another angle here.</summary>
    const float FoveationCellTan = 0.649f;

    /// <summary>Half a cell's side, in tangents from the head.</summary>
    const float FoveationCellHalf = 0.06f;

    /// <summary>A sharp cell keeps at least this share of its full-rate <see cref="ShadingBlocks.Contrast"/>.</summary>
    const float FoveationSharp = 0.8f;

    /// <summary>A coarse cell keeps at most this share. Blocks read near 0, but something smoothed them to 0.2-0.5 on
    /// Direct3D12 in the first measurements; without the image a cell reads about 1.</summary>
    const float FoveationCoarse = 0.7f;

    /// <summary>The cells read on the wall, in <see cref="FoveationCellTan"/> right and up of the head's forward; the
    /// scripted gaze looks at the same spots.</summary>
    static readonly (string Name, Vector2 At)[] FoveationCells =
    [
        ("middle", Vector2.zero),
        ("right", Vector2.right),
        ("left", Vector2.left),
        ("up", Vector2.up),
        ("down", Vector2.down),
    ];

    /// <summary>The reads at level 1: the cell the script looks at, whether the sharp area follows it, the wall's render
    /// queue and the one cell that must be sharp (-1: all of them).</summary>
    static readonly (string Name, int Gaze, bool Tracked, int Queue, int Sharp)[] FoveationReads =
    [
        ("right", 1, true, 1000, 1),
        ("left", 2, true, 1000, 2),
        ("up", 3, true, 1000, 3),
        ("down", 4, true, 1000, 4),
        ("fixed", 4, false, 1000, 0),
        ("transparent", 1, true, 3100, -1),
    ];

    /// <summary>
    /// vr.531 (#225, #6): a wall of per-pixel noise 1 m ahead, read in both eyes at the full rate and then at level 1
    /// with a scripted gaze right, left, up and down, with the fixed kind, and drawn as a transparent. Inside a 2x2 or
    /// 4x4 block neighbouring pixels are equal, so each cell's block contrast against its full-rate read tells the shading
    /// rate there: sharp where the eyes look (the middle for the fixed kind), coarse in the other four cells, and sharp
    /// everywhere on the transparent, which keeps the full rate. FAIL too when Unity logs a refused foveation dispatch
    /// meanwhile. SKIP where foveation cannot run, or with the headset hidden while MSAA is still above 1.
    /// </summary>
    IEnumerator FoveationPictureStep()
    {
        if (!FoveationImage.Available)
        {
            if (
                FoveationPolicy.ApiCanFoveate(SystemInfo.graphicsDeviceType.ToString())
                && ShadingRateInfo.supportsPerImageTile
            )
                Fail(
                    "the GPU has a per-tile shading rate, but PeakXR's image did not install (see the render.fixes warning)"
                );
            else
                stepSkip = FoveationDriver.Why ?? "render.fixes is not active";
            yield break;
        }
        if (!EyesReady(out var cam, out var display))
            yield break;

        int refused = 0;
        Application.LogCallback tap = (text, _, _) =>
        {
            if (
                text.Contains("DispatchComputeProgram", StringComparison.Ordinal)
                || text.Contains("Foveated Rendering disabled", StringComparison.Ordinal)
            )
                Interlocked.Increment(ref refused);
        };
        var level = RenderFixesFeature.Foveation;
        var tracked = RenderFixesFeature.FoveationEyeTracked;
        var smoothing = RenderFixesFeature.Antialiasing;
        var (levelWas, trackedWas, smoothingWas) = (level.Value, tracked.Value, smoothing.Value);
        OnRestore(() =>
        {
            Application.logMessageReceivedThreaded -= tap;
            level.Value = levelWas;
            tracked.Value = trackedWas;
            smoothing.Value = smoothingWas;
            FoveationImage.Level = FoveationDriver.SetLevel;
        });
        Application.logMessageReceivedThreaded += tap;
        level.Value = 1f;
        tracked.Value = true;
        // FXAA (the default) smears 2x2 blocks up to the limit; the step judges the shading rate, not the filter.
        smoothing.Value = VRAntialiasing.None;
        // MSAA has to drop to 1 first.
        yield return WaitFor(() => FoveationImage.Level >= 1f, 4f);
        if (FoveationImage.Level < 1f)
        {
            if (RenderDriver.IdlePacing)
                stepSkip = "headset hidden, so MSAA has not dropped to 1";
            else
                Fail("level 1 never applied: " + FoveationDriver.Report());
            yield break;
        }
        yield return EyesSettled();
        if (!stepOk)
            yield break;
        string avatar = HideAvatarFromReads();

        var turn = Quaternion.identity;
        var under = VRInput.TestOverride;
        Action gaze = () =>
        {
            under?.Invoke();
            VRInput.GazeTracked = true;
            VRInput.GazeRotation = VRInput.HeadRotation * turn;
        };
        VRInput.TestOverride = gaze;
        FreezeWorld();
        string notHeld = HoldView(cam);
        // After HoldView's own undo, which puts this override back: undos run in the order they were added.
        OnRestore(() =>
        {
            if (VRInput.TestOverride == gaze)
                VRInput.TestOverride = under;
            VRInput.GazeTracked = false;
        });
        if (notHeld != null)
        {
            Fail(notHeld);
            yield break;
        }
        var wall = NoiseWall(cam.transform);
        if (wall == null)
        {
            Fail("URP/Unlit is not loaded: no material for the noise wall");
            yield break;
        }

        FoveationImage.Level = 0f;
        yield return Frames(3);
        var off = new EyeImages(2);
        yield return ReadEyes(cam, display, off);
        FoveationImage.Level = 1f;
        if (off.Problem != null)
        {
            Fail("full-rate read: " + off.Problem);
            yield break;
        }
        var full = CellContrasts(off, cam.transform, out string outside);
        if (outside != null)
        {
            Fail(outside);
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>
        {
            $"{SystemInfo.graphicsDeviceType}, eyes {off.Width}x{off.Height}, cells {string.Join("/", Array.ConvertAll(FoveationCells, c => c.Name))}",
            "full rate " + CellText(full),
        };
        if (Mathf.Min(full) < FoveationCoarse)
        {
            fails.Add(
                F(
                    $"a cell reads {Mathf.Min(full):0.00} at the full rate, want {FoveationCoarse}: the noise wall is not in view, so nothing is proved"
                )
            );
            SavePair(off, "vr-531-off");
            Conclude(fails, notes);
            yield break;
        }

        // Every red so far is a coarse cell just over its limit.
        bool between = true;
        foreach (var read in FoveationReads)
        {
            var at = FoveationCells[read.Gaze].At * FoveationCellTan;
            turn = Quaternion.LookRotation(new Vector3(at.x, at.y, 1f));
            tracked.Value = read.Tracked;
            wall.renderQueue = read.Queue;
            yield return Frames(3);
            var picture = new EyeImages(2);
            yield return ReadEyes(cam, display, picture);
            if (ReadsProblem(off, picture) is { } unread)
            {
                between = false;
                fails.Add($"{read.Name}: {unread}");
                break;
            }
            var ratios = CellContrasts(picture, cam.transform, out outside);
            if (outside != null)
            {
                between = false;
                fails.Add($"{read.Name}: {outside}");
                break;
            }
            int reds = fails.Count;
            for (int i = 0; i < ratios.Length; i++)
            {
                ratios[i] /= full[i];
                int cell = i % FoveationCells.Length;
                bool sharp = read.Sharp < 0 || read.Sharp == cell;
                if (sharp ? ratios[i] >= FoveationSharp : ratios[i] <= FoveationCoarse)
                    continue;
                between &= !sharp && ratios[i] <= FoveationSharp;
                fails.Add(
                    F(
                        $"{read.Name}: the {(i < FoveationCells.Length ? "left" : "right")} eye's {FoveationCells[cell].Name} cell reads {ratios[i]:0.00}, want {(sharp ? "at least" : "at most")} {(sharp ? FoveationSharp : FoveationCoarse)}"
                    )
                );
            }
            notes.Add($"{read.Name} {CellText(ratios)}");
            if (fails.Count > reds)
                SavePair(picture, "vr-531-" + read.Name);
        }
        if (fails.Count > 0)
        {
            SavePair(off, "vr-531-off");
            if (between)
                fails.Add(
                    "between the limits: look at the saved pictures before you change the hook"
                );
        }
        int lines = Volatile.Read(ref refused);
        if (lines > 0)
            fails.Add($"{lines} refused foveation dispatch lines in Unity's log");
        notes.Add(avatar);
        Conclude(fails, notes);
    }

    /// <summary>A 1.6 m wall of noise 1 m ahead, square to the head, until the step's restore. Its material, or null
    /// without URP/Unlit.</summary>
    Material NoiseWall(Transform head)
    {
        var material = ReachGhost.DepthMaterial();
        if (material == null)
            return null;
        const int size = 512;
        var noise = new byte[4 * size * size];
#pragma warning disable CA5394, S2245 // seeded noise for a test picture, nothing security-sensitive
        new System.Random(531).NextBytes(noise);
#pragma warning restore CA5394, S2245
        for (int i = 3; i < noise.Length; i += 4)
            noise[i] = 255;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Repeat,
        };
        texture.SetPixelData(noise, 0);
        texture.Apply(false);
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        OnRestore(() =>
        {
            Destroy(quad);
            Destroy(material);
            Destroy(texture);
        });
        material.SetTexture("_BaseMap", texture);
        // A noise texel must stay smaller than an eye pixel, or neighbouring pixels share one and the wall itself reads as
        // blocks; 2560 texels per tangent cover eyes to about 4800 px wide.
        material.SetTextureScale("_BaseMap", new Vector2(8f, 8f));
        // Opaque, and first of the opaques.
        material.SetFloat("_SrcBlend", (float)BlendMode.One);
        material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        material.SetFloat("_DstBlend", (float)BlendMode.Zero);
        material.SetFloat("_DstBlendAlpha", (float)BlendMode.Zero);
        material.renderQueue = 1000;
        Strip<Collider>(quad);
        quad.transform.SetPositionAndRotation(head.position + head.forward, head.rotation);
        quad.transform.localScale = Vector3.one * 1.6f;
        var renderer = quad.GetComponent<MeshRenderer>();
        // The resident drawer keeps drawing it with the opaques after its queue has changed to a transparent's.
        ResidentDrawer.Allow(renderer, false);
        renderer.sharedMaterial = material;
        return material;
    }

    /// <summary>The block contrast of each of <see cref="FoveationCells"/> on the wall, the left eye's first.
    /// <paramref name="outside"/> names a cell an eye does not wholly see.</summary>
    static float[] CellContrasts(EyeImages read, Transform head, out string outside)
    {
        outside = null;
        int count = FoveationCells.Length;
        var into = new float[2 * count];
        for (int i = 0; i < into.Length; i++)
        {
            int eye = i / count;
            var (name, at) = FoveationCells[i % count];
            int x0 = int.MaxValue;
            int y0 = int.MaxValue;
            int x1 = 0;
            int y1 = 0;
            for (int corner = 0; corner < 4; corner++)
            {
                var spot =
                    at * FoveationCellTan
                    + new Vector2((corner & 1) * 2 - 1, (corner >> 1) * 2 - 1) * FoveationCellHalf;
                var world = head.position + head.rotation * new Vector3(spot.x, spot.y, 1f);
                if (!EyePixel(read, eye, world, out int x, out int y))
                {
                    outside =
                        $"the {name} cell is out of the {(eye == 0 ? "left" : "right")} eye's view";
                    return into;
                }
                x0 = Mathf.Min(x0, x);
                y0 = Mathf.Min(y0, y);
                x1 = Mathf.Max(x1, x);
                y1 = Mathf.Max(y1, y);
            }
            into[i] = ShadingBlocks.Contrast(read.Pixels[eye], read.Width, x0, y0, x1, y1);
        }
        return into;
    }

    /// <summary><c>L 0.98/0.01/... R ...</c>, in the order of <see cref="FoveationCells"/>.</summary>
    static string CellText(float[] cells)
    {
        int count = FoveationCells.Length;
        return $"L {Eye(0)} R {Eye(count)}";

        string Eye(int from) =>
            string.Join("/", Array.ConvertAll(cells[from..(from + count)], c => F($"{c:0.00}")));
    }
}
