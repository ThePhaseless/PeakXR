using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Common;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// Whether the game effects keyed to the eye or the screen pixel look the same in both eyes with
/// <c>Render.SharedEyeEffects</c> on (<see cref="SharedEyeEffects"/>, issue #5): <c>vr.485</c> the flame's noise and
/// <c>vr.486</c> the Warpsketball's stripes, each against the same picture with the setting off.
/// </summary>
internal sealed partial class SelfTestRunner
{
    private const string NoiseEffect = "vfx-fire";
    private const string BurstEffect = "VFX_Sunscreen";
    private const float NoiseFlameSize = 0.6f;
    private const float NoiseFlameLife = 60f;
    private const float NoiseFlameAge = 0.3f;

    /// <summary>Least change (RMS of 255) the placed flame must make to count as drawn.</summary>
    private const float NoiseFlameMinRms = 2f;
    private const float StripeQuadSize = 0.5f;

    /// <summary>vr.485: one frozen flame particle 1 m ahead, read with the setting off, with a probe value in its block,
    /// with no distortion (the floor) and with the setting on. First whether a block reaches the shader at all, then
    /// whether the eyes' difference can be measured here, then the share of it the setting closes; last the spawn
    /// hook.</summary>
    IEnumerator EyeNoiseStep()
    {
        if (!EyesReady(out var cam, out var display))
            yield break;
        yield return EyesSettled();
        if (!stepOk)
            yield break;
        string avatar = HideAvatarFromReads();
        bool setting = SharedEyeEffects.Setting.Value;
        OnRestore(() => SharedEyeEffects.Setting.Value = setting);

        var head = cam.transform;
        var prefabs = LoadedPrefabs();
        var spot = head.position + head.forward;
        var holder = SpawnEffect(prefabs, NoiseEffect, spot);
        if (holder == null)
        {
            Fail(NoiseEffect + " is not loaded");
            yield break;
        }
        var flame = OnlyFlame(holder);
        if (flame == null)
        {
            Fail($"{NoiseEffect} has no {SharedEyeEffects.FireShader} particles that distort");
            yield break;
        }
        PlaceFlame(flame.GetComponent<ParticleSystem>(), spot);
        // A plain sheet just behind it: scenery seen through the flame's holes stands at another parallax in each eye,
        // and the solid floor picture has no holes to show it.
        var sheet = GameObject.CreatePrimitive(PrimitiveType.Quad);
        var plain = UIMaterials.Create(new Color(0.15f, 0.15f, 0.18f), false, 2450);
        OnRestore(() =>
        {
            Destroy(sheet);
            Destroy(plain);
        });
        Strip<Collider>(sheet);
        sheet.transform.SetPositionAndRotation(spot + (head.forward * 0.1f), head.rotation);
        sheet.transform.localScale = Vector3.one * 2f;
        sheet.GetComponent<MeshRenderer>().sharedMaterial = plain;
        yield return Frames(2);
        FreezeWorld();
        if (HoldView(cam) is { } notHeld)
        {
            Fail(notHeld);
            yield break;
        }

        var without = new EyeImages(2);
        var off = new EyeImages(2);
        var again = new EyeImages(2);
        var probe = new EyeImages(2);
        var floor = new EyeImages(2);
        var on = new EyeImages(2);
        IEnumerator Read(EyeImages into)
        {
            yield return Frames(3);
            yield return ReadEyes(cam, display, into);
        }

        // Off, so nothing but this step writes the flame's block.
        SharedEyeEffects.Setting.Value = false;
        flame.enabled = false;
        yield return Read(without);
        flame.enabled = true;
        yield return Read(off);
        yield return Read(again);
        var block = new MaterialPropertyBlock();
        block.SetVector(SharedEyeEffects.CameraPosId, head.position + (head.right * 5f));
        flame.SetPropertyBlock(block);
        yield return Read(probe);
        block.Clear();
        block.SetFloat(SharedEyeEffects.DistortionId, 0f);
        flame.SetPropertyBlock(block);
        yield return Read(floor);
        flame.SetPropertyBlock(null);
        SharedEyeEffects.Setting.Value = true;
        yield return Read(on);
        if (ReadsProblem(without, off, again, probe, floor, on) is { } unread)
        {
            Fail(unread);
            yield break;
        }

        var offLeft = EyeLuma(off, 0);
        float drawn = EyeImageMatch.Rms(offLeft, EyeLuma(without, 0));
        float still = EyeImageMatch.Rms(offLeft, EyeLuma(again, 0));
        float probeRms = EyeImageMatch.Rms(offLeft, EyeLuma(probe, 0));
        var (offGap, offShift) = EyesApart(off, without);
        var (floorGap, floorShift) = EyesApart(floor, without);
        var (onGap, onShift) = EyesApart(on, without);
        float closed = EyePatterns.Closed(offGap, onGap, floorGap);
        stepNote = F(
            $"flame {drawn:0.00}, probe {probeRms:0.00}, still {still:0.00}; residual off {offGap:0.000} (shift {offShift}), floor {floorGap:0.000} (shift {floorShift}), on {onGap:0.000} (shift {onShift}); closed {closed:0.00}; {SharedEyeEffects.TrackedCount} tracked; {avatar}"
        );
        if (drawn < NoiseFlameMinRms)
            Fail("the placed flame does not show");
        // Before any use of the floor: it is read through a block too, so with blocks ignored it equals off, and the
        // next check would only skip.
        else if (!EyePatterns.Reaches(probeRms, still))
            Fail("the property block does not reach the shader");
        else if (closed < 0f)
            stepSkip = "the eyes' difference is not measurable here: " + stepNote;
        else if (closed < EyePatterns.SharedBar)
            Fail(
                F(
                    $"the setting closes {closed:0.00} of the eyes' difference, wanted {EyePatterns.SharedBar:0.00}"
                )
            );
        if (!stepOk)
        {
            SavePair(off, "vr-485-off");
            SavePair(on, "vr-485-on");
            SavePair(floor, "vr-485-floor");
        }
        else if (stepSkip == null)
            yield return SpawnHookCheck(prefabs, head);
    }

    /// <summary>A burst spawned behind the head is tracked, with the head centre on it, before a scan could find it.</summary>
    IEnumerator SpawnHookCheck(Dictionary<string, GameObject> prefabs, Transform head)
    {
        if (!prefabs.TryGetValue(BurstEffect, out var prefab))
        {
            stepNote += $"; spawn hook not checked, {BurstEffect} is not loaded";
            yield break;
        }
        int before = SharedEyeEffects.TrackedCount;
        // Not SpawnEffect: it takes out the RemoveAfterSeconds the hook is on.
        var burst = Instantiate(
            prefab,
            head.position - (head.forward * 3f),
            prefab.transform.rotation
        );
        OnRestore(() =>
        {
            if (burst != null)
                Destroy(burst);
        });
        yield return Frames(2);
        int after = SharedEyeEffects.TrackedCount;
        stepNote += $"; {BurstEffect} spawned: {before} to {after} tracked";
        if (after <= before)
            Fail("a spawned burst was not tracked at once");
        else if (
            !Array.Exists(
                burst.GetComponentsInChildren<ParticleSystemRenderer>(true),
                r => r.HasPropertyBlock()
            )
        )
            Fail("a burst out of view has no head centre yet");
        Destroy(burst);
    }

    /// <summary>The effect's first flame that distorts, with every other renderer of it off; null without one.</summary>
    static ParticleSystemRenderer OnlyFlame(GameObject holder)
    {
        var flame = Array.Find(
            holder.GetComponentsInChildren<ParticleSystemRenderer>(),
            r =>
                r.sharedMaterial != null
                && r.sharedMaterial.shader != null
                && r.sharedMaterial.shader.name == SharedEyeEffects.FireShader
                && r.sharedMaterial.GetFloat(SharedEyeEffects.DistortionId) > 0f
        );
        if (flame != null)
            foreach (var r in holder.GetComponentsInChildren<Renderer>())
                r.enabled = r == flame;
        return flame;
    }

    /// <summary>The system's only particle: one still flame, aged like <see cref="PlaceSheets"/> does it.</summary>
    static void PlaceFlame(ParticleSystem system, Vector3 spot)
    {
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        bool world = system.main.simulationSpace == ParticleSystemSimulationSpace.World;
        system.Emit(
            new ParticleSystem.EmitParams
            {
                position = world ? spot : system.transform.InverseTransformPoint(spot),
                applyShapeToPosition = false,
                velocity = Vector3.zero,
                startSize = NoiseFlameSize,
                startLifetime = NoiseFlameLife,
            },
            1
        );
        var buffer = new ParticleSystem.Particle[1];
        int count = system.GetParticles(buffer);
        buffer[0].remainingLifetime = NoiseFlameLife * (1f - NoiseFlameAge);
        system.SetParticles(buffer, count);
    }

    /// <summary>What still differs between the eyes in what <paramref name="read"/> adds to <paramref name="without"/>,
    /// at the shift that explains most of it.</summary>
    static (float Residual, int Shift) EyesApart(EyeImages read, EyeImages without)
    {
        var left = Added(EyeLuma(read, 0), EyeLuma(without, 0));
        var right = Added(EyeLuma(read, 1), EyeLuma(without, 1));
        int w = read.Width / EyeLumaStep;
        int h = read.Height / EyeLumaStep;
        int axis = Mathf.RoundToInt(
            EyeImageMatch.AxisShift(
                Mathf.RoundToInt(read.Viewports[0].width) / EyeLumaStep,
                EyeTangents(read, 0),
                EyeTangents(read, 1)
            )
        );
        int from = Mathf.Clamp(axis - 100, 1 - w, w - 1);
        int to = Mathf.Clamp(axis + 100, 1 - w, w - 1);
        int shift = EyeImageMatch.BestShift(left, right, w, h, from, to);
        return (EyeImageMatch.Residual(left, right, w, h, shift), shift);
    }

    /// <summary>vr.486: the Warpsketball's stripe material on a flat quad 1 m ahead. With the setting off it must show
    /// the rainbow, or the step proved nothing; with it on, one light colour, the same in both eyes. The ball itself is
    /// only shot, for a person.</summary>
    IEnumerator BallStripesStep()
    {
        if (!EyesReady(out var cam, out var display))
            yield break;
        yield return EyesSettled();
        if (!stepOk)
            yield break;
        string avatar = HideAvatarFromReads();
        bool setting = SharedEyeEffects.Setting.Value;
        OnRestore(() => SharedEyeEffects.Setting.Value = setting);
        SharedEyeEffects.Setting.Value = true;
        yield return Frames(3);
        // Kept: turning the setting off forgets it.
        var stripes = SharedEyeEffects.Stripes;
        if (stripes == null)
        {
            Fail("the Warpsketball's stripe material was not found");
            yield break;
        }
        FreezeWorld();
        if (HoldView(cam) is { } notHeld)
        {
            Fail(notHeld);
            yield break;
        }

        // First, so the shot has the game's bloom.
        yield return BallShot(cam, display, stripes);
        // The stripes are HDR: the scene's glow would lay a gradient over a flat colour.
        int blooms = BloomOff();
        var head = cam.transform;
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        OnRestore(() => Destroy(quad));
        Strip<Collider>(quad);
        quad.transform.SetPositionAndRotation(head.position + head.forward, head.rotation);
        quad.transform.localScale = Vector3.one * StripeQuadSize;
        quad.GetComponent<MeshRenderer>().sharedMaterial = stripes;

        var on = new EyeImages(2);
        var off = new EyeImages(2);
        yield return Frames(3);
        yield return ReadEyes(cam, display, on);
        SharedEyeEffects.Setting.Value = false;
        yield return Frames(3);
        yield return ReadEyes(cam, display, off);
        if (ReadsProblem(on, off) is { } unread)
        {
            Fail(unread);
            yield break;
        }

        var corners = InnerCorners(quad.transform, StripeQuadSize);
        var onLeft = CutPanel(on, 0, corners);
        var onRight = CutPanel(on, 1, corners);
        var offLeft = CutPanel(off, 0, corners);
        var offRight = CutPanel(off, 1, corners);
        if (onLeft == null || onRight == null || offLeft == null || offRight == null)
        {
            Fail("the stripe quad is not wholly in view");
            yield break;
        }
        float spreadLeft = EyePatterns.Spread(onLeft);
        float spreadRight = EyePatterns.Spread(onRight);
        float rainbowLeft = EyePatterns.Spread(offLeft);
        float rainbowRight = EyePatterns.Spread(offRight);
        var left = DrawnPixels.MeanColour(onLeft);
        var right = DrawnPixels.MeanColour(onRight);
        stepNote = F(
            $"on: spread {spreadLeft:0.0}/{spreadRight:0.0}, colour {left}/{right}; off: spread {rainbowLeft:0.0}/{rainbowRight:0.0}, colour {DrawnPixels.MeanColour(offLeft)}/{DrawnPixels.MeanColour(offRight)}; bloom off in {blooms} volume profiles; {avatar}"
        );
        if (Mathf.Min(rainbowLeft, rainbowRight) < EyePatterns.RainbowSpread)
            Fail("no rainbow with the setting off, so this proved nothing");
        else if (Mathf.Max(spreadLeft, spreadRight) > EyePatterns.FlatSpread)
            Fail("the stripes are not one flat colour");
        else if (!EyePatterns.SameColour(left, right, EyePatterns.FlatStep))
            Fail("the stripes' colour differs between the eyes");
        else if (left.R < EyePatterns.MinStripeRed)
            Fail("the stripes sink into the ball's blue");
        if (!stepOk)
        {
            SavePair(on, "vr-486-on");
            SavePair(off, "vr-486-off");
        }
    }

    /// <summary>Saves what each eye sees of a plain copy of the ball 0.6 m ahead (<c>vr-486-ball</c>). Not judged.</summary>
    IEnumerator BallShot(Camera cam, UnityEngine.XR.XRDisplaySubsystem display, Material stripes)
    {
        var source = Array.Find(
            Resources
                .Load<GameObject>(SharedEyeEffects.BallPrefab)
                .GetComponentsInChildren<MeshRenderer>(true),
            r => Array.IndexOf(r.sharedMaterials, stripes) >= 0
        );
        var ball = new GameObject("PeakXR.SelfTest.Ball");
        OnRestore(() =>
        {
            if (ball != null)
                Destroy(ball);
        });
        ball.transform.localScale = source.transform.lossyScale;
        ball.AddComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
        var drawn = ball.AddComponent<MeshRenderer>();
        drawn.sharedMaterials = source.sharedMaterials;
        var head = cam.transform;
        ball.transform.position += head.position + (head.forward * 0.6f) - drawn.bounds.center;
        yield return Frames(3);
        var shot = new EyeImages(2);
        yield return ReadEyes(cam, display, shot);
        SavePair(shot, "vr-486-ball");
        Destroy(ball);
    }

    /// <summary>The corners of a square panel of <paramref name="size"/> metres, pulled in by 15 % so its box in an eye
    /// holds nothing but the panel.</summary>
    static List<Vector3> InnerCorners(Transform panel, float size)
    {
        var across = panel.right * (size * 0.5f * 0.85f);
        var up = panel.up * (size * 0.5f * 0.85f);
        var centre = panel.position;
        return
        [
            centre - across - up,
            centre + across - up,
            centre - across + up,
            centre + across + up,
        ];
    }

    /// <summary>The panel's pixels in one eye; null when it is not wholly in view.</summary>
    static byte[] CutPanel(EyeImages read, int eye, List<Vector3> corners)
    {
        var box = EyeBox(read, eye, corners, out float inside);
        return inside > 0.999f ? WidgetPixels.Cut(read.Pixels[eye], read.Width, box) : null;
    }
}
