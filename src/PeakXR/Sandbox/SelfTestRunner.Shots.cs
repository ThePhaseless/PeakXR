using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Common;
using PeakXR.UI.Menu;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.Sandbox;

/// <summary>
/// The self-test's screenshots: JPEG through <see cref="ShotWriter"/>, one <c>shots.jsonl</c> line per image
/// (<c>a-shots.jsonl</c> in the two-client test), so every picture names its step, tag, view and, after the run,
/// the step's verdict. In VR the first-person picture is the left eye as rendered (render pass 0 at the end of the
/// headset's context, so aimed shots keep their aim); in flat play, or when the eye cannot be read, the screen.
///
/// The contract other steps build on:
/// <list type="bullet">
/// <item><see cref="ShotNow"/>: first-person, waits up to 0.6 s for a clear view (no fade, no loading room) and
/// up to 2 s until the frame is taken.</item>
/// <item><see cref="Witness"/>: the local character from the side and the front, through a camera of its own.</item>
/// <item><see cref="PeerShot"/>: asks the MP observer to shoot A as it is; returns at once.</item>
/// <item><see cref="EnqueueShot"/> (harness only): queues a first-person shot of the next frame and returns at
/// once.</item>
/// </list>
/// None of them fails the step, throws or changes the verdict. A capture problem of a blocking call
/// (<see cref="ShotNow"/>, <see cref="Witness"/>, <see cref="Shot"/>) made in a running step goes to its manifest
/// line and one step note; one of a capture the step does not wait for (<see cref="EnqueueShot"/>, end shots) goes
/// to the manifest only. Called between steps, a shot belongs to the last recorded step. Never yield a blocking
/// shot between the start of a sampled window and its judgment: the step stops sampling while it waits.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How long a VR request waits for the headset's context before it shoots the screen instead.</summary>
    const float EyeShotSeconds = 1f;

    /// <summary>How long an end shot or <see cref="ShotNow"/> waits for a clear view.</summary>
    const float ClearWait = 0.6f;

    sealed class ShotRequest
    {
        public int StepIndex;
        public string Step;
        public string Tag;
        public float Asked;
        public float ClearUntil;
        public bool NoteToStep;
        public bool Taken;
        public string Fallback;
        public string Error;
    }

    readonly List<ShotRequest> shotQueue = new();
    readonly HashSet<string> shotNames = new(StringComparer.Ordinal);
    ShotWriter shots;
    WitnessCamera witness;
    string shotPrefix;
    int witnessHeadDrawn = -1;

    /// <summary>Creates the writer, pump and eye hook on the first shot, so both scripts get them.</summary>
    bool EnsureShots()
    {
        if (shots != null)
            return true;
        if (shotDir == null)
            return false;
        bool mp = MpDirectory != null;
        shotPrefix = mp ? "a-" : "";
        shots = new ShotWriter(
            shotDir,
            mp ? ShotManifest.A : ShotManifest.SinglePlayer,
            m => Plugin.Log.LogWarning(m)
        );
        RenderPipelineManager.endContextRendering += ShotContextEnd;
        StartCoroutine(ShotPump());
        return true;
    }

    void DisposeShots()
    {
        RenderPipelineManager.endContextRendering -= ShotContextEnd;
        RenderPipelineManager.beginCameraRendering -= CountWitnessHead;
        witness?.Destroy();
        witness = null;
        shots?.Destroy();
        shots = null;
    }

    /// <summary>The running step's index and id, or the last recorded step's between steps.</summary>
    (int Index, string Step) ShotStep()
    {
        if (report.CurrentId != null)
            return (report.Steps.Count, report.CurrentId);
        int last = report.Steps.Count - 1;
        return (last, last >= 0 ? report.Steps[last].Id : "none");
    }

    /// <summary>A file name not used yet this run: a second shot with the same tag in one step gets <c>-2</c>.</summary>
    string ShotFile(int index, string step, string tag, string view)
    {
        var file = ShotManifest.ImageName(shotPrefix, index, step, tag, view);
        for (int n = 2; !shotNames.Add(file); n++)
            file = ShotManifest.ImageName(shotPrefix, index, step, tag + "-" + n, view);
        return file;
    }

    ShotRequest Enqueue(int index, string step, string tag, float clearWait, bool noteToStep)
    {
        if (!EnsureShots())
            return null;
        var r = new ShotRequest
        {
            StepIndex = index,
            Step = step,
            Tag = tag,
            Asked = Now,
            ClearUntil = Now + clearWait,
            NoteToStep = noteToStep && report.CurrentId != null,
        };
        shots.Enqueued();
        shotQueue.Add(r);
        return r;
    }

    /// <summary>Waits until <paramref name="r"/> is taken (2 s at most) and notes a problem for a blocking call.</summary>
    IEnumerator Taken(ShotRequest r)
    {
        if (r == null)
            yield break;
        float end = Now + 2f;
        while (!r.Taken && Now < end)
            yield return null;
        if (!r.Taken)
            ShotProblem(r.NoteToStep, $"shot {r.Tag} not taken in 2 s");
        else if (r.Error != null)
            ShotProblem(r.NoteToStep, $"shot {r.Tag}: {r.Error}");
    }

    void ShotProblem(bool toStep, string what)
    {
        if (toStep && report.CurrentId != null)
            stepExtras.Add(what);
    }

    /// <summary>First-person, now: waits up to 0.6 s for a clear view and up to 2 s until the frame is taken.</summary>
    internal IEnumerator ShotNow(string tag)
    {
        var (index, step) = ShotStep();
        yield return Taken(Enqueue(index, step, tag, ClearWait, noteToStep: true));
    }

    /// <summary>A first-person shot of the next frame that the caller does not wait for (inside a sampled window);
    /// its problems go to the manifest only.</summary>
    internal void EnqueueShot(string tag)
    {
        var (index, step) = ShotStep();
        Enqueue(index, step, tag, 0f, noteToStep: false);
    }

    /// <summary>The end shot of a step recorded without <see cref="Run"/> (skips, housekeeping failures): no clear
    /// wait, so a batch of skips does not queue 0.6 s each.</summary>
    internal void EnqueueEndShot(int stepIndex, string id) =>
        Enqueue(stepIndex, id, "end", 0f, noteToStep: false);

    /// <summary>A named shot (aimed shots, panels): the next frame, no clear wait; waits until it is taken.</summary>
    IEnumerator Shot(string name)
    {
        var (index, step) = ShotStep();
        yield return Taken(Enqueue(index, step, name, 0f, noteToStep: true));
    }

    /// <summary>
    /// The end of a <see cref="Run"/> step: first-person after up to 0.6 s for a clear view, and in the
    /// single-player script a witness pair for steps that move the body (<c>vr.</c>, <c>use.</c>, <c>mob.</c>).
    /// </summary>
    IEnumerator EndShots(int stepIndex, string id)
    {
        yield return Taken(Enqueue(stepIndex, id, "end", ClearWait, noteToStep: false));
        if (
            MpDirectory == null
            && (
                id.StartsWith("vr.", StringComparison.Ordinal)
                || id.StartsWith("use.", StringComparison.Ordinal)
                || id.StartsWith("mob.", StringComparison.Ordinal)
            )
            && Character.localCharacter != null
            && !LoadingScreenHandler.loading
            && hiddenBody.Count == 0
        )
            WitnessPair(stepIndex, id, "end", toStep: false);
    }

    /// <summary>The local character from the side and the front (<see cref="WitnessCamera"/>).</summary>
    internal IEnumerator Witness(string tag)
    {
        var (index, step) = ShotStep();
        var c = Character.localCharacter;
        string problem =
            c == null ? "no local character"
            : hiddenBody.Count > 0 ? "body hidden"
            : null;
        if (problem != null)
        {
            ShotProblem(true, $"witness {tag}: {problem}");
            if (EnsureShots())
                foreach (var view in WitnessViews)
                    shots.AppendLine(
                        index,
                        ShotWriter
                            .Meta(index, step, tag, view)
                            .Str("file", null)
                            .Str("error", problem)
                    );
            yield break;
        }
        WitnessPair(index, step, tag, toStep: true);
    }

    static readonly string[] WitnessViews = { "side", "front" };

    void WitnessPair(int index, string step, string tag, bool toStep)
    {
        if (!EnsureShots())
            return;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var head = VRSession.Active && rig != null ? rig.HeadCamera : null;
        var main = MainCamera.instance != null ? MainCamera.instance.GetComponent<Camera>() : null;
        try
        {
            witness ??= new WitnessCamera(head != null ? head : main);
            witness.Match(head != null ? head : main, main);
            var forward = head != null ? head.transform.forward : c.data.lookDirection_Flat;
            RenderPipelineManager.beginCameraRendering += CountWitnessHead;
            try
            {
                for (int v = 0; v < 2; v++)
                {
                    var meta = ShotWriter.Meta(index, step, tag, WitnessViews[v]);
                    witness.Place(
                        c.Center,
                        forward,
                        v == 0 ? 90f : 0f,
                        HelperFunctions.terrainMapMask,
                        meta
                    );
                    AddFrameState(meta);
                    witnessHeadDrawn = -1;
                    witness.Camera.Render();
                    meta.Str("headDrawn", F($"{witnessHeadDrawn}/{OwnHead.Hidden.Count}"));
                    witness.Send(shots, ShotFile(index, step, tag, WitnessViews[v]), index, meta);
                }
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= CountWitnessHead;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ShotProblem(toStep, $"witness {tag}: {e.Message}");
            shots.AppendLine(
                index,
                ShotWriter.Meta(index, step, tag, "side").Str("file", null).Str("error", e.Message)
            );
        }
    }

    /// <summary>Added after OwnHead's handler, so it sees the state OwnHead set for the witness (as vr.247 does).</summary>
    void CountWitnessHead(ScriptableRenderContext context, Camera cam)
    {
        if (witness != null && cam == witness.Camera)
            witnessHeadDrawn = DrawnHeads();
    }

    /// <summary>Fade, loading room and render scale at capture time.</summary>
    static void AddFrameState(JsonLine meta)
    {
        if (VRSession.Active && FadeView.Alpha >= 0.01f)
            meta.Num("faded", FadeView.Alpha);
        if (LoadingSpace.RoomUp)
            meta.Bool("loadingRoom", true);
        meta.Num("renderScale", RenderDriver.CurrentScale);
    }

    /// <summary>Serves VR requests from the headset's own render: the left eye, pass 0, layer 0.</summary>
    void ShotContextEnd(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (shotQueue.Count == 0 || !VRSession.Active)
            return;
        var rig = VRRig.Instance;
        var head = rig != null ? rig.HeadCamera : null;
        if (head == null || !cameras.Contains(head))
            return;
        bool clear = ViewClear;
        for (int i = 0; i < shotQueue.Count; i++)
        {
            var r = shotQueue[i];
            if (r.Fallback != null || (!clear && Now < r.ClearUntil))
                continue;
            var display = XRRuntimeInfo.Display;
            var target = display != null ? display.GetRenderTextureForRenderPass(0) : null;
            if (target == null || target.antiAliasing > 1)
            {
                r.Fallback =
                    target == null ? "render pass 0 has no texture" : "eye target has MSAA";
                continue;
            }
            shotQueue.RemoveAt(i--);
            Take(r);
            try
            {
                var meta = ShotWriter.Meta(r.StepIndex, r.Step, r.Tag, "eye");
                AddFrameState(meta);
                meta.Raw("cam", ShotWriter.Cam(head));
                shots.FromTexture(
                    target,
                    0,
                    false,
                    ShotFile(r.StepIndex, r.Step, r.Tag, "eye"),
                    r.StepIndex,
                    meta
                );
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Failed(r, "eye", e.Message);
            }
        }
    }

    void Take(ShotRequest r)
    {
        r.Taken = true;
        shots.Dequeued();
    }

    void Failed(ShotRequest r, string view, string error)
    {
        r.Error = error;
        shots.AppendLine(
            r.StepIndex,
            ShotWriter.Meta(r.StepIndex, r.Step, r.Tag, view).Str("file", null).Str("error", error)
        );
    }

    /// <summary>Flat requests, and VR ones the eye could not serve, from the screen at the end of the frame.</summary>
    IEnumerator ShotPump()
    {
        var endOfFrame = new WaitForEndOfFrame();
        while (shots != null)
        {
            if (shotQueue.Count == 0)
            {
                yield return null;
                continue;
            }
            yield return endOfFrame;
            try
            {
                ServeScreen();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // The pump must outlive one bad capture: the script and its end shots depend on it.
                Plugin.Log.LogWarning($"[selftest] shot pump: {e.Message}");
            }
        }
    }

    void ServeScreen()
    {
        var rig = VRRig.Instance;
        bool eye = VRSession.Active && rig != null && rig.HeadCamera != null;
        bool clear = !VRSession.Active || ViewClear;
        for (int i = 0; i < shotQueue.Count; i++)
        {
            var r = shotQueue[i];
            bool late = Now > r.Asked + EyeShotSeconds;
            if (eye && r.Fallback == null && !late)
                continue;
            if (!clear && Now < r.ClearUntil)
                continue;
            shotQueue.RemoveAt(i--);
            Take(r);
            try
            {
                var meta = ShotWriter.Meta(r.StepIndex, r.Step, r.Tag, "screen");
                AddFrameState(meta);
                var main =
                    MainCamera.instance != null ? MainCamera.instance.GetComponent<Camera>() : null;
                meta.Raw("cam", ShotWriter.Cam(eye ? rig.HeadCamera : main));
                if (VRSession.Active)
                    meta.Str(
                        "fallback",
                        r.Fallback ?? (eye ? "no head context in 1 s" : "no head camera")
                    );
                shots.CaptureScreenNow(
                    ShotFile(r.StepIndex, r.Step, r.Tag, "screen"),
                    r.StepIndex,
                    meta
                );
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Failed(r, "screen", e.Message);
            }
        }
    }

    /// <summary>Waits up to <paramref name="seconds"/> until no shot is queued, read back or encoded, so a frame-time
    /// window or the quit does not overlap one.</summary>
    IEnumerator DrainShots(float seconds)
    {
        if (shots != null)
            yield return shots.Drain(seconds);
    }

    /// <summary>
    /// After the drain: a <c>not taken before quit</c> line for each request still queued, then the manifest
    /// rewritten with every step's verdict and note. Returns the summary line.
    /// </summary>
    string FinishShots()
    {
        if (shots == null)
            return "shots: 0 files, 0.0 MB, 0 not written";
        foreach (var r in shotQueue)
        {
            shots.Dequeued();
            shots.AppendLine(
                r.StepIndex,
                ShotWriter
                    .Meta(r.StepIndex, r.Step, r.Tag, VRSession.Active ? "eye" : "screen")
                    .Str("file", null)
                    .Str("error", "not taken before quit")
            );
        }
        shotQueue.Clear();
        shots.Rewrite(
            (index, line) =>
            {
                if (index < 0 || index >= report.Steps.Count)
                    return line;
                var s = report.Steps[index];
                var note = s.Note ?? "";
                return ShotManifest.WithResult(
                    line,
                    s.Skipped ? "SKIP"
                        : s.Passed ? "PASS"
                        : "FAIL",
                    note.Length > 300 ? note.Substring(0, 300) : note
                );
            }
        );
        return F(
            $"shots: {shots.Written} files, {shots.Bytes / (1024.0 * 1024.0):0.0} MB, {shots.NotWritten} not written"
        );
    }
}
