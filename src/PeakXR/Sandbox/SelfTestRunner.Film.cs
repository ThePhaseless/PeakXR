using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.Sandbox;

/// <summary>
/// The step film (<see cref="SelfTestFeature.FilmFlag"/>): a bug that happens over time, such as a looping emote
/// (#440), needs a video on its issue, and the rig has no display to record (gamescope headless). While a listed step
/// runs, frames from one view go to <c>film-&lt;step&gt;-&lt;view&gt;/NNNNN.jpg</c> beside the shots, paced by
/// <see cref="FilmClock"/>, with one <c>index.jsonl</c> line per written frame (its capture time <c>t</c>), so
/// <c>tools/film.sh</c> plays them in real time however many frames the rig dropped. The front and side views come
/// from a witness camera of the film's own, placed once along the forward the step started with and then carried with
/// the body, so a head turn does not swing it; the eye view reads the left eye back as the eye shots do. Frames stay
/// out of <c>shots.jsonl</c> and its counts. Without the flag nothing here runs.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The longest film: about 200 MB of frames at 15 fps, and under 10 MB of video.</summary>
    const float FilmSeconds = 90f;

    const string FilmIndex = "index.jsonl";

    /// <summary>Frames in flight past which the next one is skipped: an eye frame takes a 10 MB buffer.</summary>
    const int FilmInFlight = 2;

    /// <summary>How far the body may go before the witness looks for a clear view again.</summary>
    const float FilmReplace = 2f;

    StepFilter filmSteps;
    string filmView = "front";
    float filmFps = FilmClock.DefaultFps;

    /// <summary>The step being filmed, null between films.</summary>
    string filmStep;
    string filmViewNow;
    int filmStepIndex;
    bool filmEyeHooked;
    FilmClock filmClock;
    ShotWriter filmShots;
    WitnessCamera filmCamera;
    Character filmOf;
    Vector3 filmForward;
    Vector3 filmPlacedAt;
    Vector3 filmOffset;

    /// <summary>A place of the step's own for the front and side views: where the camera stands and what it looks at, for
    /// a step whose point is two bodies. Null films A's body; every film starts so.</summary>
    Func<(Vector3 At, Vector3 Aim)> filmSpot;

    /// <summary>Reads the film flags once at the start; false after aborting on a bad one.</summary>
    bool ParseFilm()
    {
        var steps = SelfTestFeature.ValueOf(SelfTestFeature.FilmFlag);
        if (steps == null)
            return true;
        if (!StepFilter.TryParse(steps, out var parsed, out var bad))
            return FilmAbort(SelfTestFeature.FilmFlag, bad);
        var none = parsed.MatchingNothing(SelfTestIds.Known, SelfTestIds.DynamicPrefixes);
        if (none.Length > 0)
            return FilmAbort(
                SelfTestFeature.FilmFlag,
                $"matches no step: {string.Join(", ", none)} (filter '{steps}')"
            );
        if (
            SelfTestFeature.ValueOf(SelfTestFeature.FilmViewFlag) is { } view
            && !FilmClock.TryParseView(view, out filmView, out bad)
        )
            return FilmAbort(SelfTestFeature.FilmViewFlag, bad);
        if (
            SelfTestFeature.ValueOf(SelfTestFeature.FilmFpsFlag) is { } fps
            && !FilmClock.TryParseFps(fps, out filmFps, out bad)
        )
            return FilmAbort(SelfTestFeature.FilmFpsFlag, bad);
        filmSteps = parsed;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] film {string.Join(", ", parsed.Patterns)} from the {filmView} view at {filmFps:0.#} fps, {FilmSeconds:0} s at most each"
            )
        );
        return true;
    }

    bool FilmAbort(string flag, string bad)
    {
        Abort($"{flag}: {bad}");
        return false;
    }

    void BeginFilm(string id)
    {
        if (filmSteps == null || !filmSteps.Matches(id) || shotDir == null)
            return;
        // Flat play has no eye: the front witness films instead.
        string view = filmView == "eye" && !VRSession.Active ? "front" : filmView;
        // Named as the shots are: a step id's dots and any character a path may refuse become '_'.
        string folder = $"film-{SelfTestReport.SafeName(id)}-{view}";
        var dir = Path.Combine(shotDir, folder);
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.LogWarning(UserPath.Redact($"[selftest] film {id}: no folder: {e.Message}"));
            return;
        }
        filmStep = id;
        filmViewNow = view;
        filmStepIndex = report.Steps.Count;
        filmShots = new ShotWriter(dir, FilmIndex, m => Plugin.Log.LogWarning(m));
        filmClock = new FilmClock(Now, filmFps, FilmSeconds);
        filmOf = null;
        filmSpot = null;
        if (view == "eye")
        {
            RenderPipelineManager.endContextRendering += FilmEye;
            filmEyeHooked = true;
        }
        else
            StartCoroutine(FilmWitness(id));
        Plugin.Log.LogInfo(
            $"[selftest] film {id}: filming the {view} view{(view != filmView ? " (no eye in flat play)" : "")} into {folder}/"
        );
    }

    /// <summary>Stops the film of the step that just ran; true when there was one, whose frames
    /// <see cref="DrainFilm"/> then waits for.</summary>
    bool EndFilm()
    {
        if (filmStep == null)
            return false;
        UnhookFilmEye();
        Plugin.Log.LogInfo(
            F(
                $"[selftest] film {filmStep}: {filmClock.Frames} frames, {filmClock.Skipped} skipped while earlier ones were on their way to disk"
            )
        );
        filmStep = null;
        return true;
    }

    /// <summary>Up to 5 s for the last frames to reach the disk, so the next step's cost does not include them and
    /// the quit does not cut them off.</summary>
    IEnumerator DrainFilm()
    {
        var writer = filmShots;
        yield return writer.Drain(5f);
        if (writer.Pending > 0)
            Plugin.Log.LogWarning($"[selftest] film: {writer.Pending} frames not written in 5 s");
    }

    void UnhookFilmEye()
    {
        if (!filmEyeHooked)
            return;
        RenderPipelineManager.endContextRendering -= FilmEye;
        filmEyeHooked = false;
    }

    void DisposeFilm()
    {
        UnhookFilmEye();
        filmStep = null;
        filmCamera?.Destroy();
        filmCamera = null;
    }

    /// <summary>Asks the clock for this frame; logs the cap when it is reached and stops the eye hook.</summary>
    bool FilmDue()
    {
        bool capped = filmClock.Capped;
        if (filmClock.Due(Now, filmShots.Pending >= FilmInFlight))
            return true;
        if (!capped && filmClock.Capped)
        {
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] film {filmStep}: stopped at {FilmSeconds:0} s, {filmClock.Frames} frames"
                )
            );
            UnhookFilmEye();
        }
        return false;
    }

    string FilmFile => F($"{filmClock.Frames:00000}.jpg");

    /// <summary>At the end of each frame, as the witness shots, so the arms are posed as the eyes drew them.</summary>
    IEnumerator FilmWitness(string id)
    {
        var endOfFrame = new WaitForEndOfFrame();
        while (filmStep == id && !filmClock.Capped)
        {
            yield return endOfFrame;
            var c = Character.localCharacter;
            if (filmStep != id || c == null || hiddenBody.Count > 0 || !FilmDue())
                continue;
            try
            {
                FilmWitnessFrame(c);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                filmShots.AppendError(
                    filmStepIndex,
                    ShotWriter.Meta(filmStepIndex, id, "film", filmViewNow),
                    e.Message
                );
            }
        }
    }

    void FilmWitnessFrame(Character c)
    {
        var centre = c.Center;
        if (filmOf != c || (centre - filmPlacedAt).sqrMagnitude > FilmReplace * FilmReplace)
        {
            var rig = VRRig.Instance;
            var head = VRSession.Active && rig != null ? rig.HeadCamera : null;
            var main =
                MainCamera.instance != null ? MainCamera.instance.GetComponent<Camera>() : null;
            var look = head != null ? head : main;
            // The forward the film started with, kept: a head turn must not swing the camera.
            if (filmOf == null)
                filmForward = head != null ? head.transform.forward : c.data.lookDirection_Flat;
            filmCamera ??= new WitnessCamera(look);
            filmCamera.Match(look, main);
            filmCamera.Place(c, filmForward, filmViewNow == "side" ? 90f : 0f, new JsonLine());
            filmOf = c;
            filmPlacedAt = centre;
            filmOffset = filmCamera.Camera.transform.position - centre;
        }
        else
            filmCamera.Camera.transform.position = centre + filmOffset;
        if (filmSpot != null)
        {
            var (at, aim) = filmSpot();
            filmCamera.Camera.transform.SetPositionAndRotation(
                at,
                Quaternion.LookRotation(aim - at, Vector3.up)
            );
            // The body view is placed afresh once the spot is gone.
            filmOf = null;
        }
        var meta = ShotWriter
            .Meta(filmStepIndex, filmStep, "film", filmViewNow)
            .Num("n", filmClock.Frames);
        filmCamera.Shoot(filmShots, FilmFile, filmStepIndex, meta);
    }

    /// <summary>The left eye as the headset rendered it, as the eye shots read it (<see cref="ShotContextEnd"/>).</summary>
    void FilmEye(ScriptableRenderContext context, List<Camera> cameras)
    {
        // In the try: a throw would escape into URP's endContextRendering and skip the handlers after this one.
        try
        {
            if (!DrewEyes(cameras, out _, out var display) || !FilmDue())
                return;
            var meta = ShotWriter
                .Meta(filmStepIndex, filmStep, "film", "eye")
                .Num("n", filmClock.Frames);
            if (EyeTarget(display, out var target) is { } why)
            {
                filmShots.AppendError(filmStepIndex, meta, why);
                return;
            }
            filmShots.FromTexture(
                target,
                ShotWriter.TopRowFirst,
                EyeViewport(target),
                new List<(string File, int StepIndex, JsonLine Meta)>
                {
                    (FilmFile, filmStepIndex, meta),
                }
            );
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Plugin.Log.LogWarning($"[selftest] film eye: {e.Message}");
        }
    }
}
