using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Common;
using PeakXR.UI.Menu;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace PeakXR.Sandbox;

/// <summary>
/// The self-test's screenshots: JPEG through <see cref="ShotWriter"/>, one <c>shots.jsonl</c> line per image
/// (<c>a-shots.jsonl</c> in the two-client test), so every picture names its step, tag, view and, after the run,
/// the step's verdict. In VR the first-person picture is the left eye as rendered (render pass 0 at the end of the
/// headset's context, so aimed shots keep their aim, cropped to the viewport that frame drew); in flat play, while the
/// head camera draws the window (headset off), or when the eye cannot be read, the screen. Requests served in the
/// same frame share one capture.
///
/// The contract other steps build on:
/// <list type="bullet">
/// <item><see cref="ShotNow"/>: first-person, waits up to 0.6 s for a clear view (no fade, no loading room) and
/// up to 2 s more until the frame is taken.</item>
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
///
/// Manifest keys beyond the name: <c>faded</c>, <c>loadingRoom</c>, <c>renderScale</c>, <c>dayTime</c> (the game's
/// day-cycle hour, <c>DayNightManager.timeOfDay</c>, where a level has one) and <c>veil</c> (the
/// GUIManager screen effects on at 0.05 or more, plus <c>blind</c>; the witness hides head-locked overlays, the
/// status rim among them, from its render) on every eye, screen and witness line. Witness lines add <c>distance</c>,
/// <c>heading</c>, <c>occluded</c>, <c>blocked</c> (what hides the body when occluded) and <c>headDrawn</c>: the
/// head, face and hat renderers whose state reaches the witness render, of the active ones. That is a state signal;
/// vr.247's pixel A/B is the proof that the face is drawn.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How long a VR request waits for the headset's context before it shoots the screen instead.</summary>
    const float EyeShotSeconds = 1f;

    /// <summary>How long <see cref="ShotNow"/> waits for a clear view.</summary>
    const float ClearWait = 0.6f;

    /// <summary>How long an end shot waits for one: a warp keeps the view faded for 1.2 s (vr.560's note), so after
    /// <see cref="ClearWait"/> every step that ended on one left a black picture (#340).</summary>
    const float EndClearWait = 2f;

    /// <summary>Without runtime focus the fade stays up (XRBootstrapDriver), so no long wait then.</summary>
    static float EndWait => VRSession.HasFocus ? EndClearWait : ClearWait;

    sealed class ShotRequest
    {
        public int StepIndex;
        public string Step;
        public string Tag;
        public float ClearUntil;
        public ShotWait Wait;
        public bool NoteToStep;
        public bool Taken;
        public string Fallback;
        public string Error;

        /// <summary>The view and frame it was taken from (set once taken).</summary>
        public string View;
        public int Frame = -1;
    }

    readonly List<ShotRequest> shotQueue = new();

    /// <summary>The requests one capture serves (<see cref="ServeBatch"/>).</summary>
    readonly List<ShotRequest> batch = new();
    readonly HashSet<string> shotNames = new(StringComparer.Ordinal);
    ShotWriter shots;
    WitnessCamera witness;
    string shotPrefix;
    int witnessHeadDrawn = -1;
    int witnessHeadTotal = -1;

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
        DisposeFilm();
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
            ClearUntil = Now + clearWait,
            Wait = new ShotWait(Now + clearWait),
            NoteToStep = noteToStep && report.CurrentId != null,
        };
        shots.Enqueued();
        shotQueue.Add(r);
        return r;
    }

    /// <summary>Waits until <paramref name="r"/> is taken (2 s past its clear wait at most) and notes a problem for a
    /// blocking call.</summary>
    IEnumerator Taken(ShotRequest r)
    {
        if (r == null)
            yield break;
        while (!r.Taken && Now < r.ClearUntil + 2f)
            yield return null;
        if (!r.Taken)
            ShotProblem(r.NoteToStep, $"shot {r.Tag} not taken in time");
        else if (r.Error != null)
            ShotProblem(r.NoteToStep, $"shot {r.Tag}: {r.Error}");
    }

    void ShotProblem(bool toStep, string what)
    {
        if (toStep && report.CurrentId != null)
            stepExtras.Add(what);
    }

    /// <summary>First-person, now: waits up to 0.6 s for a clear view and up to 2 s more until the frame is taken.</summary>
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

    /// <summary>The end shot of a step recorded without <see cref="Run"/> (skips, housekeeping failures): it waits for
    /// a clear view in the queue, so a batch of skips waits once, together (<see cref="EarlierShots"/>).</summary>
    internal void EnqueueEndShot(int stepIndex, string id) =>
        Enqueue(stepIndex, id, "end", EndWait, noteToStep: false);

    /// <summary>Waits, at the start of a <see cref="Run"/> step, until the shots asked for before it are taken. A skip
    /// does not wait for its own, so the next step's setup could warp in the same frame: the pictures of vr.90 and
    /// vr.91 showed that warp's black (#340).</summary>
    IEnumerator EarlierShots() =>
        WaitFor(() => shots == null || shotQueue.Count == 0, EndClearWait + 2f);

    /// <summary>A named shot (aimed shots, panels): the next frame, no clear wait; waits until it is taken.</summary>
    IEnumerator Shot(string name)
    {
        var (index, step) = ShotStep();
        yield return Taken(Enqueue(index, step, name, 0f, noteToStep: true));
    }

    /// <summary>
    /// The end of a <see cref="Run"/> step: first-person after up to 2 s for a clear view, and in the
    /// single-player script a witness pair for steps that move the body (<c>vr.</c>, <c>use.</c>, <c>mob.</c>).
    /// </summary>
    IEnumerator EndShots(int stepIndex, string id)
    {
        yield return Taken(Enqueue(stepIndex, id, "end", EndWait, noteToStep: false));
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
                    shots.AppendError(index, ShotWriter.Meta(index, step, tag, view), problem);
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
        // The view being shot: a throw leaves it and the views after it unshot, each with its error line.
        int v = 0;
        try
        {
            witness ??= new WitnessCamera(head != null ? head : main);
            witness.Match(head != null ? head : main, main);
            var forward = head != null ? head.transform.forward : c.data.lookDirection_Flat;
            RenderPipelineManager.beginCameraRendering += CountWitnessHead;
            try
            {
                for (; v < WitnessViews.Length; v++)
                {
                    var meta = ShotWriter.Meta(index, step, tag, WitnessViews[v]);
                    witness.Place(c, forward, v == 0 ? 90f : 0f, meta);
                    AddFrameState(meta);
                    witnessHeadDrawn = -1;
                    witnessHeadTotal = -1;
                    witness.Camera.Render();
                    meta.Str("headDrawn", F($"{witnessHeadDrawn}/{witnessHeadTotal}"));
                    var error = witness.Send(
                        shots,
                        ShotFile(index, step, tag, WitnessViews[v]),
                        index,
                        meta
                    );
                    if (error != null)
                        ShotProblem(toStep, $"witness {tag} {WitnessViews[v]}: {error}");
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
            for (; v < WitnessViews.Length; v++)
                shots.AppendError(
                    index,
                    ShotWriter.Meta(index, step, tag, WitnessViews[v]),
                    e.Message
                );
        }
    }

    /// <summary>Added after OwnHead's handler, so it sees the state OwnHead set for the witness (as vr.247 does).
    /// A state signal (<see cref="DrawnHeadsFor"/>); vr.247's pixel A/B proves the face is drawn.</summary>
    void CountWitnessHead(ScriptableRenderContext context, Camera cam)
    {
        if (witness != null && cam == witness.Camera)
            witnessHeadDrawn = DrawnHeadsFor(cam, out witnessHeadTotal);
    }

    /// <summary>The <c>veil</c> entries of one manifest line, reused.</summary>
    static readonly List<string> veil = new();

    /// <summary>Fade, loading room, render scale, the day-cycle hour and any status veil at capture time.</summary>
    static void AddFrameState(JsonLine meta)
    {
        if (VRSession.Active && FadeView.Alpha >= 0.01f)
            meta.Num("faded", FadeView.Alpha);
        if (LoadingSpace.RoomUp)
            meta.Bool("loadingRoom", true);
        meta.Num("renderScale", RenderDriver.CurrentScale);
        // The game's day-cycle hour (DayNightManager.cs:51): the sky's tint in a shot follows it.
        var day = DayNightManager.instance;
        if (day != null)
            meta.Num("dayTime", day.timeOfDay);
        veil.Clear();
        var gui = GUIManager.instance;
        if (gui != null)
            foreach (var field in UI.Status.UIStatusFeature.ScreenFxFields)
            {
                // sharedMaterial: once ScreenVFX has used renderer.material it returns that instance, never a new one.
                if (
                    field.GetValue(gui) is ScreenVFX fx
                    && fx != null
                    && fx.renderer != null
                    && fx.gameObject.activeInHierarchy
                    && fx.renderer.sharedMaterial != null
                    && fx.renderer.sharedMaterial.GetFloat(PoisonIntensityId) is var i and >= 0.05f
                )
                    veil.Add(F($"{field.Name} {i:0.00}"));
            }
        float blind = Comfort.ComfortEventsPatches.BlindWash.Strength;
        if (blind >= 0.05f)
            veil.Add(F($"blind {blind:0.00}"));
        if (veil.Count > 0)
            meta.Str("veil", string.Join(", ", veil));
    }

    /// <summary>
    /// Serves VR requests from the headset's own render: the left eye, pass 0, layer 0, all requests ready now from one
    /// capture. Only a context that drew the eyes: while the head camera draws the window (the flat view with the
    /// headset off, DesktopMirror.FlatView) it still renders in a context, and the eye target then holds an older
    /// frame, which during a real headset-off belongs to the runtime.
    /// </summary>
    void ShotContextEnd(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (shotQueue.Count == 0 || !DrewEyes(cameras, out var head, out var display))
            return;
        bool clear = ViewClear;
        batch.Clear();
        foreach (var r in shotQueue)
            if (r.Fallback == null && r.Wait.Ready(clear, Now))
                batch.Add(r);
        if (batch.Count == 0)
            return;
        if (EyeTarget(display, out var target) is { } why)
        {
            // No eye will come from this display: ServeScreen shoots the window at once.
            foreach (var r in batch)
                r.Fallback = why;
            return;
        }
        var region = EyeViewport(target);
        ServeBatch(
            "eye",
            head,
            null,
            targets => shots.FromTexture(target, ShotWriter.TopRowFirst, region, targets)
        );
    }

    /// <summary>Whether this render context drew the headset's eyes, with the head camera and display: not while the
    /// head camera draws the window (the flat view with the headset off, DesktopMirror.FlatView).</summary>
    static bool DrewEyes(List<Camera> cameras, out Camera head, out XRDisplaySubsystem display)
    {
        var rig = VRSession.Active ? VRRig.Instance : null;
        head = rig != null ? rig.HeadCamera : null;
        display = head != null ? XRRuntimeInfo.Display : null;
        return display != null
            && cameras.Contains(head)
            // The flat view draws the window: another headset camera here (LoadingCamera) leaves the eye stale.
            && Rig.DesktopMirror.Flat == null
            && Rig.HeadsetContext.Renders(cameras);
    }

    /// <summary>The left eye's render target (pass 0), or why it cannot be read back.</summary>
    static string EyeTarget(XRDisplaySubsystem display, out RenderTexture target)
    {
        target = null;
        // In the try: a throw would escape into URP's endContextRendering and skip the handlers after this one.
        try
        {
            if (display.GetRenderPassCount() == 0)
                return "no render pass";
            target = display.GetRenderTextureForRenderPass(0);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return "eye target: " + e.Message;
        }
        return target == null ? "render pass 0 has no texture"
            : target.antiAliasing > 1 ? "eye target has MSAA"
            : null;
    }

    /// <summary>
    /// The part of the eye target this frame drew, as EyeMatrixFeature recorded it: the whole target while the
    /// viewport scale is 1 (RenderDriver pins it), cropped right if a runtime ever draws a smaller one. In the target's
    /// own row order, as the eye-pixel steps read it (Eyes.cs HoleVerdict). Null, for the whole target, when the eye was
    /// not recorded this frame.
    /// </summary>
    static RectInt? EyeViewport(RenderTexture target)
    {
        var eye = EyeMatrixFeature.Eyes[0];
        if (eye.Frame != Time.frameCount || eye.Viewport.width < 1f || eye.Viewport.height < 1f)
            return null;
        int x = Mathf.Clamp(Mathf.RoundToInt(eye.Viewport.x), 0, target.width - 1);
        int y = Mathf.Clamp(Mathf.RoundToInt(eye.Viewport.y), 0, target.height - 1);
        return new RectInt(
            x,
            y,
            Mathf.Clamp(Mathf.RoundToInt(eye.Viewport.width), 1, target.width - x),
            Mathf.Clamp(Mathf.RoundToInt(eye.Viewport.height), 1, target.height - y)
        );
    }

    /// <summary>
    /// Takes every request in <see cref="batch"/> and hands them all to one <paramref name="capture"/>, which writes the
    /// same image under each one's name: a run of skips recorded in one frame reads the frame back once. Each request
    /// keeps the capture's immediate error for <see cref="Taken"/>; a throw gives each its error line.
    /// </summary>
    void ServeBatch(
        string view,
        Camera cam,
        string fallback,
        Func<List<(string File, int StepIndex, JsonLine Meta)>, string> capture
    )
    {
        foreach (var r in batch)
        {
            shotQueue.Remove(r);
            Take(r);
            r.View =
                (r.Fallback ?? fallback) == null
                    ? view
                    : view + " (" + (r.Fallback ?? fallback) + ")";
            r.Frame = Time.frameCount;
        }
        try
        {
            var targets = new List<(string File, int StepIndex, JsonLine Meta)>(batch.Count);
            foreach (var r in batch)
            {
                var meta = ShotWriter.Meta(r.StepIndex, r.Step, r.Tag, view);
                AddFrameState(meta);
                meta.Raw("cam", ShotWriter.Cam(cam));
                if ((r.Fallback ?? fallback) is { } why)
                    meta.Str("fallback", why);
                targets.Add((ShotFile(r.StepIndex, r.Step, r.Tag, view), r.StepIndex, meta));
            }
            var error = capture(targets);
            foreach (var r in batch)
                r.Error = error;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            foreach (var r in batch)
                Failed(r, view, e.Message);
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
        shots.AppendError(r.StepIndex, ShotWriter.Meta(r.StepIndex, r.Step, r.Tag, view), error);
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
        var head = VRSession.Active && rig != null ? rig.HeadCamera : null;
        // In VR, why no eye will come: then the window is shot at once. The head camera draws the window while the
        // headset is off (DesktopMirror.Flat) or in the exclusive fallback, and the eye target is stale then.
        string noEye =
            !VRSession.Active ? null
            : head == null ? "no head camera"
            : Rig.DesktopMirror.Flat != null || !Rig.HeadsetContext.ToHeadset(head)
                ? "the head camera draws the window"
            : null;
        bool eye = VRSession.Active && noEye == null;
        bool clear = !VRSession.Active || ViewClear;
        batch.Clear();
        foreach (var r in shotQueue)
        {
            bool late = r.Wait.EyeLate(clear, Now, EyeShotSeconds);
            if (eye && r.Fallback == null ? late : r.Wait.Ready(clear, Now))
                batch.Add(r);
        }
        if (batch.Count == 0)
            return;
        var main = MainCamera.instance != null ? MainCamera.instance.GetComponent<Camera>() : null;
        ServeBatch(
            "screen",
            head != null ? head : main,
            VRSession.Active ? noEye ?? "no head context in 1 s" : null,
            shots.CaptureScreenNow
        );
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
            shots.AppendError(
                r.StepIndex,
                ShotWriter.Meta(r.StepIndex, r.Step, r.Tag, VRSession.Active ? "eye" : "screen"),
                "not taken before quit"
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
