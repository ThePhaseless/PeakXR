using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.XRInput;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>vr.472 (#6): <see cref="SharedShadowMap"/> draws the sun's shadow map once for both eyes; see
    /// <see cref="SamePictureStep"/>. SKIP with Render.SharedEyeCulling off or when no frame drew sun shadows in both
    /// eyes here.</summary>
    IEnumerator SharedShadowMapStep()
    {
        if (!RenderFixesFeature.SharedEyeCulling.Value || !EyeCulling.Active)
        {
            stepSkip = RenderFixesFeature.SharedEyeCulling.Value
                ? $"shared eye culling is not running ({EyeCulling.Problem})"
                : "Render.SharedEyeCulling is off";
            yield break;
        }
        var share = SharedShadowMap.Share;
        int reused0 = 0;
        int drawn0 = 0;
        yield return SamePictureStep(
            SharedShadowMap.Setting,
            false,
            true,
            null,
            SharedShadowMap.Available,
            "vr-472",
            () =>
            {
                reused0 = share.Reused;
                drawn0 = share.Drawn;
            },
            () =>
            {
                int reused = share.Reused - reused0;
                int drawn = share.Drawn - drawn0;
                if (reused + drawn == 0)
                    return (null, null, "no frame drew sun shadows in both eyes here");
                string note =
                    $"{reused} of {reused + drawn} second-eye passes reused the map{(drawn > 0 ? $" (last drawn: {share.LastMiss})" : "")}";
                return (
                    note,
                    reused == 0 ? "the second eye never reused the first eye's map" : null,
                    null
                );
            }
        );
    }

    /// <summary>vr.473 (#6): <see cref="LeanPrepass.Mode.DepthOnly"/> trades the depth-normal prepass for a depth-only
    /// one; see <see cref="SamePictureStep"/>. FAIL when a depth-normal prepass still runs (the note names the passes
    /// asking for normals), no depth-only one does, or an eye has no early depth. The note also gives
    /// <see cref="LeanPrepass.Mode.NoPrepass"/>'s distance from the off read, which does not fail. Then a decal projector,
    /// switched on far below the map, must bring the decal passes and the prepass back, and switched off must let them go
    /// (#308: a spider's shadow warns of the spider).</summary>
    IEnumerator LeanPrepassStep()
    {
        int kept0 = 0;
        int trimmed0 = 0;
        int normals0 = 0;
        int depths0 = 0;
        string offInputs = null;
        LeanPrepass.ListRequesters = true;
        yield return SamePictureStep(
            LeanPrepass.Setting,
            LeanPrepass.Mode.Off,
            LeanPrepass.Mode.DepthOnly,
            LeanPrepass.Mode.NoPrepass,
            LeanPrepass.Available,
            "vr-473",
            () =>
            {
                kept0 = LeanPrepass.DecalsKept;
                trimmed0 = LeanPrepass.FogTrimmed;
                normals0 = LeanPrepass.NormalPrepasses;
                depths0 = LeanPrepass.DepthPrepasses;
                offInputs = LeanPrepass.Requesters;
                LeanPrepass.ListRequesters = true;
            },
            () =>
            {
                int normals = LeanPrepass.NormalPrepasses - normals0;
                int depths = LeanPrepass.DepthPrepasses - depths0;
                var eyes = EyeMatrixFeature.Eyes;
                string note =
                    $"off: {offInputs}; on: {LeanPrepass.Requesters}, decals kept out {LeanPrepass.DecalsKept - kept0} (live {LeanPrepass.LiveDecals}), fog trimmed {LeanPrepass.FogTrimmed - trimmed0}, depth-normal prepasses {normals}, depth-only {depths}, early depth L {eyes[0].EarlyDepth} R {eyes[1].EarlyDepth}; HBAO feature {HbaoFeature()}";
                string failure =
                    normals > 0 ? $"{normals} depth-normal prepasses still ran"
                    : depths == 0
                        ? "no depth-only prepass ran, so the opaques would read stale depth"
                    : !eyes[0].EarlyDepth || !eyes[1].EarlyDepth
                        ? "an eye had no early depth copy, so its transparents would read stale depth"
                    : null;
                return (note, failure, null);
            }
        );
        if (!stepOk || stepSkip != null)
            yield break;

        var was = LeanPrepass.Setting.Value;
        var decal = new GameObject("PeakXR vr.473 decal");
        decal.transform.position = new Vector3(0f, -10000f, 0f);
        OnRestore(() =>
        {
            if (decal != null)
                UnityEngine.Object.Destroy(decal);
            LeanPrepass.Setting.Value = was;
        });
        LeanPrepass.Setting.Value = LeanPrepass.Mode.DepthOnly;
        yield return Frames(3);
        int drawn0 = LeanPrepass.DecalsDrawn;
        int normals1 = LeanPrepass.NormalPrepasses;
        decal.AddComponent<DecalProjector>();
        yield return Frames(5);
        int drawn = LeanPrepass.DecalsDrawn - drawn0;
        int back = LeanPrepass.NormalPrepasses - normals1;
        UnityEngine.Object.Destroy(decal);
        yield return Frames(3);
        int kept1 = LeanPrepass.DecalsKept;
        yield return Frames(5);
        int keptAgain = LeanPrepass.DecalsKept - kept1;
        LeanPrepass.Setting.Value = was;
        stepNote +=
            $"; a live decal projector let the decal passes through {drawn} times with {back} depth-normal prepasses, and once gone they were kept out {keptAgain} times";
        if (drawn == 0 || back == 0)
            Fail("a live decal projector did not bring the decal passes and their prepass back");
        else if (keptAgain == 0)
            Fail("the decal passes stayed after the projector went");
    }

    /// <summary>vr.476 (#6): <see cref="IdlePasses"/> keeps the Scary pass out of the eyes while its strength is 0; see
    /// <see cref="SamePictureStep"/>. FAIL when it was never kept out. Then, with the switch on, the material's
    /// strength at <see cref="IdlePass.ScaryThreshold"/> must let the pass back through, and back at 0 keep it out.</summary>
    IEnumerator IdlePassesStep()
    {
        int kept0 = 0;
        yield return SamePictureStep(
            IdlePasses.Setting,
            false,
            true,
            null,
            IdlePasses.Available,
            "vr-476",
            () => kept0 = IdlePasses.ScaryKept,
            () =>
            {
                int kept = IdlePasses.ScaryKept - kept0;
                return (
                    $"Scary pass kept out of {kept} eye passes",
                    kept == 0
                        ? "the Scary pass was never kept out (strength not 0, or no such feature)"
                        : null,
                    null
                );
            }
        );
        if (!stepOk || stepSkip != null || IdlePasses.ScaryMaterial == null)
            yield break;
        var material = IdlePasses.ScaryMaterial;
        var id = Shader.PropertyToID("_Strength");
        float strength = material.GetFloat(id);
        var was = IdlePasses.Setting.Value;
        OnRestore(() =>
        {
            if (material != null)
                material.SetFloat(id, strength);
            IdlePasses.Setting.Value = was;
        });
        IdlePasses.Setting.Value = true;
        material.SetFloat(id, IdlePass.ScaryThreshold);
        int drawn0 = IdlePasses.ScaryDrawn;
        yield return Frames(4);
        int drawn = IdlePasses.ScaryDrawn - drawn0;
        material.SetFloat(id, strength);
        int kept1 = IdlePasses.ScaryKept;
        yield return Frames(4);
        int keptAgain = IdlePasses.ScaryKept - kept1;
        IdlePasses.Setting.Value = was;
        stepNote +=
            $"; at strength {IdlePass.ScaryThreshold} it drew {drawn} times, back at {strength} kept out {keptAgain}";
        if (drawn == 0)
            Fail("the Scary pass stayed out at its threshold strength");
        else if (keptAgain == 0)
            Fail("the Scary pass was not kept out again at strength 0");
    }

    /// <summary>The shipped URP_Renderer's HBAO feature: on, off or absent.</summary>
    static string HbaoFeature()
    {
        if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp)
            return "absent";
        foreach (var data in urp.rendererDataList)
        {
            if (data == null)
                continue;
            foreach (var feature in data.rendererFeatures)
                if (feature != null && feature.GetType().Name == "HBAORendererFeature")
                    return feature.isActive ? "on" : "off";
        }
        return "absent";
    }

    /// <summary>Off reads taken, past the first two, while the frozen view still moves (#6: b52's vr.472 compared
    /// against a 7 of 255 floor right after the freeze).</summary>
    const int SamePictureStillReads = 6;

    /// <summary>
    /// A render switch that must leave the picture as it was (Core <see cref="SamePicture"/>). Once the view settles,
    /// with the world frozen, the avatar hidden and each eye held on its view (<see cref="HoldView"/>), the eyes are read at <paramref name="off"/> until two reads in a row
    /// agree within <see cref="SamePicture.StillLimit"/> (FAIL with both saved if they never do), then once at
    /// <paramref name="on"/> and once at <paramref name="off"/> again: the on read is judged against the off read before
    /// it, whole eye and per tile, and the off read after it says how far the view moved meanwhile.
    /// <paramref name="begin"/> runs as the on read starts and <paramref name="engaged"/> after it: the note, a failure
    /// (the switch did not engage) or a skip reason. A non-null <paramref name="measured"/> gets one more read whose
    /// distance only goes into the note. The switch goes back to what it was.
    /// </summary>
    IEnumerator SamePictureStep<T>(
        ConfigEntry<T> setting,
        T off,
        T on,
        object measured,
        bool available,
        string shot,
        Action begin,
        Func<(string Note, string Failure, string Skip)> engaged,
        Func<EyeImages, int, bool, HiddenCells> hidden = null
    )
    {
        if (!EyesReady(out var cam, out var display))
            yield break;
        if (!available)
        {
            Fail(
                $"{setting.Definition.Key}'s patches did not install (see the render.fixes warning)"
            );
            yield break;
        }
        var was = setting.Value;
        OnRestore(() => setting.Value = was);
        setting.Value = off;
        // Settle before the freeze: the eye model's first stand only lands while time runs (b51: vr.472 and vr.473 gave
        // up at 25 s with the world frozen).
        yield return EyesSettled();
        if (!stepOk)
            yield break;
        string avatar = HideAvatarFromReads();
        FreezeWorld();
        if (HoldView(cam) is { } notHeld)
            avatar += "; " + notHeld;
        var sampledAt = XRInputSampler.SampledHeadPosition;
        var sampledTurn = XRInputSampler.SampledHeadRotation;
        string HeadMoved() =>
            F(
                $"the headset moved {Vector3.Distance(sampledAt, XRInputSampler.SampledHeadPosition) * 1000f:0.0} mm and {Quaternion.Angle(sampledTurn, XRInputSampler.SampledHeadRotation):0.00} deg over the reads"
            );

        var before = new EyeImages(2);
        var offRead = new EyeImages(2);
        yield return ReadEyes(cam, display, before);
        yield return ReadEyes(cam, display, offRead);
        int extraReads = 0;
        while (
            ReadsProblem(before, offRead) == null
            && !StillPair(before, offRead)
            && extraReads < SamePictureStillReads
        )
        {
            before = offRead;
            offRead = new EyeImages(2);
            yield return ReadEyes(cam, display, offRead);
            extraReads++;
        }
        string problem = ReadsProblem(before, offRead);
        if (problem != null)
        {
            Fail("read with the switch off: " + problem);
            yield break;
        }
        if (!StillPair(before, offRead))
        {
            Fail(
                F(
                    $"{SamePicture.NotStill}: {extraReads + 2} off reads, the last two L {EyeImageMatch.Rms(EyeLuma(before, 0), EyeLuma(offRead, 0)):0.00} R {EyeImageMatch.Rms(EyeLuma(before, 1), EyeLuma(offRead, 1)):0.00} of 255 apart; {HeadMoved()}"
                )
            );
            SavePair(before, shot + "-still-a");
            SavePair(offRead, shot + "-still-b");
            yield break;
        }

        setting.Value = on;
        yield return Frames(3);
        begin();
        var onRead = new EyeImages(2);
        yield return ReadEyes(cam, display, onRead);
        var (note, failure, skip) = engaged();
        setting.Value = off;
        yield return Frames(3);
        var after = new EyeImages(2);
        yield return ReadEyes(cam, display, after);
        string also = "";
        if (measured is T value && onRead.Problem == null && skip == null)
        {
            setting.Value = value;
            yield return Frames(3);
            var extra = new EyeImages(2);
            yield return ReadEyes(cam, display, extra);
            also =
                extra.Problem != null
                    ? $"; {value}: {extra.Problem}"
                    : $"; {value} against off L {EyeImageMatch.Rms(EyeLuma(offRead, 0), EyeLuma(extra, 0)):0.00} R {EyeImageMatch.Rms(EyeLuma(offRead, 1), EyeLuma(extra, 1)):0.00} of 255";
        }
        setting.Value = was;
        problem = ReadsProblem(offRead, onRead, after);
        if (problem != null)
        {
            Fail("read with the switch on or after it: " + problem);
            yield break;
        }
        if (skip != null)
        {
            stepSkip = skip;
            yield break;
        }
        int w = offRead.Width / EyeLumaStep;
        int h = offRead.Height / EyeLumaStep;
        var verdicts = new string[2];
        var text = new StringBuilder();
        for (int eye = 0; eye < 2; eye++)
        {
            var onLuma = EyeLuma(onRead, eye);
            var offLuma = EyeLuma(offRead, eye);
            var afterLuma = EyeLuma(after, eye);
            string maskNote = null;
            string masked =
                hidden != null
                    ? LeaveOutHidden(hidden, offRead, eye, onLuma, offLuma, afterLuma, out maskNote)
                    : null;
            var reading = EyeImageMatch.ReadSwap(onLuma, offLuma, afterLuma, w, h, 0f, 0f);
            verdicts[eye] = masked ?? SamePicture.Judge(reading);
            text.Append(eye == 0 ? "L " : ", R ")
                .Append(
                    F(
                        $"{reading.Rms:0.00} (tile {reading.WorstTile:0.00}, {reading.TilesPastNoise} past noise; off before/after {reading.StillRms:0.00}{maskNote})"
                    )
                );
        }
        stepNote = F(
            $"{avatar}; {extraReads + 2} off reads to still; {on} against off {text} of 255{also}; {HeadMoved()}; {note}"
        );
        if (failure != null)
            Fail(failure);
        string changed = verdicts[0] != null ? "L: " + verdicts[0] : null;
        if (verdicts[1] != null)
            changed = (changed != null ? changed + "; " : "") + "R: " + verdicts[1];
        if (changed != null)
        {
            Fail($"{setting.Definition.Key}: {changed}");
            SavePair(offRead, shot + "-off");
            SavePair(onRead, shot + "-on");
            SavePair(after, shot + "-after");
        }
    }

    /// <summary>Boxed luma cells a switch may change because the lens never shows them (vr.477): any part of the cell
    /// (<see cref="Touched"/>, with the cells beside it its spill reaches) or all of it (<see cref="Covered"/>).</summary>
    private sealed class HiddenCells
    {
        public bool[] Touched;
        public bool[] Covered;
    }

    /// <summary>
    /// For <see cref="SamePictureStep"/>: takes the cells <paramref name="hidden"/> names out of the judgement
    /// (Core <see cref="HiddenArea.Neutralize"/>), with the read's rows in the order <see cref="ShotWriter.TopRowFirst"/>
    /// gives. Null, or why not: the cells the switch covers must change by more than 2 of 255 and three times what the
    /// frozen view moved there between the off reads, and the same cells read in the other row order (the control) must
    /// not change clearly more, which a mask drawn or read upside down would. On a mask the same both ways up the two
    /// read the same. <paramref name="note"/> gives the numbers.
    /// </summary>
    static string LeaveOutHidden(
        Func<EyeImages, int, bool, HiddenCells> hidden,
        EyeImages read,
        int eye,
        float[] on,
        float[] off,
        float[] after,
        out string note
    )
    {
        note = null;
        bool top = ShotWriter.TopRowFirst;
        var cells = hidden(read, eye, top);
        var control = hidden(read, eye, !top);
        if (cells == null || control == null)
            return null;
        float changed = HiddenArea.MeanChange(on, off, cells.Covered);
        float mirrored = HiddenArea.MeanChange(on, off, control.Covered);
        float still = HiddenArea.MeanChange(after, off, cells.Covered);
        // Read before Neutralize: what the mask leaves in its corners against the picture it hides.
        float masked = HiddenArea.Mean(on, cells.Covered);
        float hid = HiddenArea.Mean(off, cells.Covered);
        HiddenArea.Neutralize(on, after, off, cells.Touched);
        note = F(
            $"; hidden cells changed {changed:0.0}, still {still:0.0}, the same read upside down {mirrored:0.0}; they read {masked:0.0} masked, {hid:0.0} not"
        );
        if (Array.IndexOf(cells.Covered, true) < 0)
        {
            note += "; no cell fully hidden: where it landed is not judged";
            return null;
        }
        if (changed <= Mathf.Max(2f, 3f * still))
            return F($"the mask left the cells it covers as they were ({changed:0.0} of 255)");
        // The bloom is off here: a corner darker than the picture only loses it light, a brighter one would glow into
        // the picture the lens shows.
        if (masked > hid + 2f)
            return F(
                $"the mask left its corners brighter than the picture it hides ({masked:0.0} against {hid:0.0} of 255): bloom would spread them into view"
            );
        return mirrored > 1.25f * changed + 1f
            ? F(
                $"the mask landed upside down: its cells changed {changed:0.0}, the same read upside down {mirrored:0.0}"
            )
            : null;
    }

    /// <summary>vr.477 (#6): <see cref="HiddenAreaMask"/> keeps each eye from drawing the corners its lens never
    /// shows; see <see cref="SamePictureStep"/>, judged only over the cells the mask does not reach
    /// (<see cref="LeaveOutHidden"/>), with the game's bloom off for the step (<see cref="BloomOff"/>). SKIP when the
    /// runtime gives no mesh, or one cut for another view (the mod keeps that one out). FAIL when an eye's mesh was
    /// refused because it covers the eye's axis, or never drew.</summary>
    IEnumerator HiddenAreaStep()
    {
        int drawn0 = 0;
        int noMesh0 = 0;
        // Whether the runtime gives the mesh with the switch as the run started (see the docs' rig steps).
        int seen0 = HiddenAreaMask.MeshSeen;
        int missing0 = HiddenAreaMask.MeshMissing;
        yield return Frames(3);
        string atStart = F(
            $"with the switch {(HiddenAreaMask.Setting.Value ? "on" : "off")} the runtime gave a mesh in {HiddenAreaMask.MeshSeen - seen0} of {HiddenAreaMask.MeshSeen - seen0 + HiddenAreaMask.MeshMissing - missing0} eye passes"
        );
        atStart += F($"; bloom off in {BloomOff()} volume profiles");
        yield return SamePictureStep(
            HiddenAreaMask.Setting,
            false,
            true,
            null,
            true,
            "vr-477",
            () =>
            {
                drawn0 = HiddenAreaMask.Drawn;
                noMesh0 = HiddenAreaMask.NoMesh;
            },
            () =>
            {
                int drawn = HiddenAreaMask.Drawn - drawn0;
                int noMesh = HiddenAreaMask.NoMesh - noMesh0;
                if (HiddenAreaMask.Problem != null)
                    return (null, HiddenAreaMask.Problem, null);
                if (drawn == 0 && noMesh > 0)
                    return (
                        null,
                        null,
                        $"the runtime gave no hidden-area mesh in {noMesh} eye passes; {atStart}"
                    );
                var text = new StringBuilder(atStart).Append("; ");
                string failure = null;
                string misfit = null;
                for (int eye = 0; eye < 2; eye++)
                {
                    var e = HiddenAreaMask.Eyes[eye];
                    text.Append(eye == 0 ? "L " : ", R ")
                        .Append(
                            F(
                                $"{e.SourceVertices} vertices, {(e.Triangles?.Length ?? 0) / 3} triangles, {e.Fraction * 100f:0.0}% hidden, hole ({e.Hole.x:0.000}, {e.Hole.y:0.000}) axis ({e.Axis.x:0.000}, {e.Axis.y:0.000})"
                            )
                        );
                    if (e.WrongView)
                        misfit ??= $"{(eye == 0 ? "left" : "right")} mask not drawn: {e.Refused}";
                    else if (e.Refused != null)
                        failure ??= $"{(eye == 0 ? "left" : "right")} mask not drawn: {e.Refused}";
                }
                text.Append(
                    F(
                        $"; mask drawn in {drawn} eye passes, built {HiddenAreaMask.Builds} times so far"
                    )
                );
                // The runtime's fault, and the mod kept its mesh out of the picture: nothing to compare.
                if (failure == null && misfit != null)
                    return (null, null, $"{misfit}; {text}");
                if (drawn == 0)
                    failure ??= "the mask never drew";
                return (text.ToString(), failure, null);
            },
            HiddenAreaCellsOf
        );
    }

    /// <summary>
    /// Switches the game's bloom off in every Volume profile until the step's restore, and returns in how many it was
    /// on. Bloom spreads light about 100 px, so a masked corner darkened bright spots far past
    /// <see cref="HiddenArea.SpillCells"/> (b62: 1.6-4.7 of 255 in up to 4 tiles an eye, never brighter): light lost
    /// from a corner the lens hides, not a fault of the mask.
    /// </summary>
    int BloomOff()
    {
        var off = new HashSet<Bloom>();
        OnRestore(() =>
        {
            foreach (var bloom in off)
                if (bloom != null)
                    bloom.active = true;
        });
        foreach (
            var volume in FindObjectsByType<Volume>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None
            )
        )
        {
            TurnOff(volume.sharedProfile);
            if (volume.HasInstantiatedProfile())
                TurnOff(volume.profile);
        }
        return off.Count;

        void TurnOff(VolumeProfile profile)
        {
            if (profile == null || !profile.TryGet(out Bloom bloom) || !bloom.active)
                return;
            bloom.active = false;
            off.Add(bloom);
        }
    }

    /// <summary>The cells eye <paramref name="eye"/>'s mask reaches in <paramref name="read"/>, or null without a
    /// built mask.</summary>
    static HiddenCells HiddenAreaCellsOf(EyeImages read, int eye, bool rowsFromTop)
    {
        var e = HiddenAreaMask.Eyes[eye];
        if (e.U == null || e.Refused != null)
            return null;
        int w = read.Width / EyeLumaStep;
        int h = read.Height / EyeLumaStep;
        var cells = new HiddenCells { Touched = new bool[w * h], Covered = new bool[w * h] };
        var view = read.Viewports[eye];
        HiddenArea.Cells(
            e.U,
            e.V,
            e.Triangles,
            w,
            h,
            EyeLumaStep,
            view.x,
            view.y,
            view.width,
            view.height,
            read.Height,
            rowsFromTop,
            cells.Touched,
            cells.Covered
        );
        cells.Touched = HiddenArea.Grow(cells.Touched, w, h, HiddenArea.SpillCells);
        return cells;
    }

    /// <summary>Two reads of the frozen view that agree in both eyes (<see cref="SamePicture.Still"/>).</summary>
    static bool StillPair(EyeImages a, EyeImages b) =>
        SamePicture.Still(EyeImageMatch.Rms(EyeLuma(a, 0), EyeLuma(b, 0)))
        && SamePicture.Still(EyeImageMatch.Rms(EyeLuma(a, 1), EyeLuma(b, 1)));
}
