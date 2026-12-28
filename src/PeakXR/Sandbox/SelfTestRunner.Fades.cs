using System;
using System.Collections;
using System.Collections.Generic;
using Peak;
using PeakXR.Comfort;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Common;
using PeakXR.UI.RunFlow;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace PeakXR.Sandbox;

/// <summary>
/// Fades judged frame by frame (issue #216): steps used to read only a peak, which passed a fade that went black late,
/// opened early or left a jump in view. <see cref="SampleFade"/> records a <see cref="FadeTrace"/> on the product's own
/// clock (<c>Time.unscaledTime</c>, RunFlowRuntime ticks its fades on it) and <see cref="FadeJudge"/> rules on it; at the
/// hold the eyes' own pixels must be black (<see cref="FadeDarkProof"/>, #170 item 5).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Samples the fade every frame, the first before the first yield so a caller that triggers and starts
    /// it in one frame records the trigger frame. Ends when <paramref name="done"/> (asked after each sample) says so,
    /// or after <paramref name="seconds"/>.</summary>
    /// <param name="holders">When given, takes one entry per change of who asks for the fade
    /// (<see cref="VRFade.Holder"/>) while anything does, as seconds from the first sample: a later black then names
    /// its owner instead of reading as this fade opening late.</param>
    static IEnumerator SampleFade(
        FadeTrace trace,
        Func<bool> busy,
        Func<bool> jump,
        Func<bool> done,
        float seconds,
        List<string> holders = null
    )
    {
        float end = Now + seconds;
        float first = Time.unscaledTime;
        string holder = "none";
        while (true)
        {
            bool j = jump();
            trace.Sample(Time.unscaledTime, VRFade.Target, FadeView.Alpha, busy(), j);
            if (holders != null)
            {
                string now = VRFade.Holder;
                if (now != holder && holders.Count < MaxHolderNotes)
                    holders.Add(
                        F($"{Time.unscaledTime - first:0.00} s {now} ({VRFade.Target:0.00})")
                    );
                holder = now;
            }
            if (done() || Now > end)
                yield break;
            yield return null;
        }
    }

    /// <summary>Most holder changes one fade's note lists.</summary>
    const int MaxHolderNotes = 24;

    /// <summary>The holder changes <see cref="SampleFade"/> listed, as one note.</summary>
    static string HolderNote(List<string> holders) =>
        "fade asked by: " + (holders.Count == 0 ? "nobody" : string.Join(", ", holders));

    /// <summary>Runs <paramref name="body"/> and calls <paramref name="after"/> however it ends (a guarded
    /// background sampler's done flag).</summary>
    static IEnumerator Flagged(IEnumerator body, Action after)
    {
        try
        {
            yield return body;
        }
        finally
        {
            after();
        }
    }

    /// <summary>Both eyes' dark share at a fade's hold, read in the background so the sampling never pauses.</summary>
    sealed class DarkProof
    {
        public bool Started;
        public bool Done;
        public float Left = -1f;
        public float Right = -1f;

        /// <summary>The left eye's mean colour and the eye target's format, for the note.</summary>
        public string Colour;

        /// <summary>Why the eyes could not be read; the proof is then "not checked", not failed.</summary>
        public string Problem;
    }

    /// <summary>Reads both eyes under the full fade (<see cref="ReadEyes"/> with <c>faded</c>) and fails an eye that is
    /// not at least <see cref="DrawnPixels.FadeDark"/> black: the fade sphere draws last, so only something drawn over
    /// it shows. Each eye's mean colour must also be black (<see cref="DrawnPixels.MeanBlack"/>), not the grade's red
    /// floor (#234), unless the wall cue was up, which keeps post-processing on. Saves the left eye as
    /// <paramref name="shot"/>.</summary>
    IEnumerator FadeDarkProof(DarkProof result, List<string> fails, string shot)
    {
        try
        {
            var display = XRRuntimeInfo.Display;
            var rig = VRRig.Instance;
            var cam = rig != null ? rig.HeadCamera : null;
            int passes = display != null ? display.GetRenderPassCount() : 0;
            if (cam == null || passes == 0)
            {
                result.Problem = "no head camera or XR display";
                yield break;
            }
            var eyes = new EyeImages(passes);
            yield return ReadEyes(cam, display, eyes, faded: true);
            if (eyes.Problem != null)
            {
                result.Problem = eyes.Problem;
                yield break;
            }
            SaveEye(eyes, shot);
            bool cue = eyes.WallCue;
            for (int i = 0; i < passes && i < 2; i++)
            {
                float share = DrawnPixels.DarkShare(eyes.Pixels[i]);
                var mean = DrawnPixels.MeanColour(eyes.Pixels[i]);
                if (i == 0)
                {
                    result.Left = share;
                    result.Colour =
                        $"mean colour ({mean.R}, {mean.G}, {mean.B}) of 255 in {eyes.Format}, post {(eyes.PostOff ? "off" : "kept")}"
                        + (cue ? ", wall cue up" : "");
                }
                else
                    result.Right = share;
                string side = i == 0 ? "L" : "R";
                if (share < DrawnPixels.FadeDark)
                    fails.Add(F($"eye {side} only {share:0.00} dark at the hold"));
                else if (!cue && !DrawnPixels.MeanBlack(mean))
                    fails.Add(
                        $"eye {side} not black at the hold: mean colour ({mean.R}, {mean.G}, {mean.B}), post {(eyes.PostOff ? "off" : "kept")}"
                    );
            }
        }
        finally
        {
            result.Done = true;
        }
    }

    /// <summary>Guard's failure callback for a background <see cref="FadeDarkProof"/>.</summary>
    static Action<Exception> ProofFault(DarkProof p) =>
        e => p.Problem = e == null ? "timed out" : $"{e.GetType().Name}: {e.Message}";

    /// <summary>Waits for a started proof and notes its shares, or that it was not checked.</summary>
    static IEnumerator AwaitDarkProof(DarkProof p, List<string> notes)
    {
        yield return WaitFor(() => p.Done, EyeReadSeconds + 1f);
        if (!p.Done)
            notes.Add("not checked: dark proof did not finish");
        else if (p.Problem != null)
            notes.Add("not checked: dark proof: " + p.Problem);
        else
            notes.Add(
                F(
                    $"dark share L {p.Left:0.00}, R {(p.Right < 0f ? "not read (one render pass)" : F($"{p.Right:0.00}"))}, {p.Colour}"
                )
            );
    }

    /// <summary>Longer than a fade that ends by itself: the warp fade gives up its hold after 4 s and opens in 0.35 s
    /// (RunFlowRuntime); the eye guard watches for 3 s after a jump and holds black for 5 s at most (EyeGuard).</summary>
    const float FadeClearSeconds = 10f;

    /// <summary>After <paramref name="what"/> in the running step faded the view: waits until it is clear again and
    /// notes who asks for the fade now and how long that took; fails the step when it stays up.</summary>
    IEnumerator FadeClears(string what)
    {
        if (!VRSession.Active)
            yield break;
        string holder = VRFade.Holder;
        float from = Now;
        yield return WaitFor(() => FadeClear, FadeClearSeconds);
        if (FadeClear)
            stepExtras.Add(
                holder == "none"
                    ? $"no fade left after {what}"
                    : F($"fade after {what}: {holder}, clear in {Now - from:0.0} s")
            );
        else
            Fail(
                F(
                    $"view still faded {FadeClearSeconds:0} s after {what}: asked by {VRFade.Holder}, target {VRFade.Target:0.00}, drawn {FadeView.Alpha:0.00}"
                )
            );
    }

    static bool FadeClear => VRFade.Target <= FadeTrace.Clear && FadeView.Alpha <= FadeTrace.Clear;

    /// <summary>
    /// vr.560: a warp of 8-10 m (<c>Character.WarpPlayer</c>, decomp Character.cs:1899, through
    /// <c>WarpPlayerRPC</c> :1867) with <c>UI.RunFlow.FadeOnWarp</c> on snaps the view black in the warp's own frame,
    /// holds it at least the warp channel's 0.25 s with every head jump covered, both eyes dark, and opens within the
    /// 0.35 s fade-in plus 0.5 s; with it off no fade rises. The value found is put back.
    /// </summary>
    IEnumerator WarpFadeStep()
    {
        var cfg = RunFlowFeature.Settings;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (cfg == null || c == null || rig == null || rig.Head == null)
        {
            SetupFailed("no run flow settings, character or rig");
            yield break;
        }
        bool was = cfg.FadeOnWarp.Value;
        bodyRestore += () => cfg.FadeOnWarp.Value = was;
        var fails = new List<string>();
        var notes = new List<string>();
        foreach (bool on in new[] { true, false })
        {
            string pass = on ? "FadeOnWarp on" : "FadeOnWarp off";
            cfg.FadeOnWarp.Value = on;
            Recover();
            yield return WaitFor(() => FadeClear && !c.warping, 3f);
            if (!FadeClear)
            {
                fails.Add(
                    F(
                        $"{pass}: a fade was already on before the warp (drawn {FadeView.Alpha:0.00}, target {VRFade.Target:0.00})"
                    )
                );
                break;
            }
            var forward = Flat(rig.Head.forward);
            if (!WarpSpot(c, rig, forward, 10f, 8f, out var dest, out int blockedSpots))
            {
                SetupFailed(
                    $"no ground 8-10 m ahead to warp to with the eye in the open ({blockedSpots} spots put it in rock)"
                );
                yield break;
            }
            var trace = new FadeTrace();
            var proof = new DarkProof();
            var head = rig.Head;
            var lastHead = head.position;
            bool Jumped()
            {
                var p = head.position;
                bool j = (p - lastHead).sqrMagnitude > 1f;
                lastHead = p;
                return j;
            }
            float clearSince = -1f;
            bool guardBlack = false;
            var holders = new List<string>();
            warpedForProp = true;
            float triggerAt = Time.unscaledTime;
            if (!SandboxActions.Warp(c, CentreOver(c, dest)))
            {
                SetupFailed("the warp was refused (not the master client)");
                yield break;
            }
            yield return SampleFade(
                trace,
                () => c.warping,
                Jumped,
                () =>
                {
                    if (on && !proof.Started && trace.BlackAt >= 0f)
                    {
                        proof.Started = true;
                        StartCoroutine(
                            Guard(
                                FadeDarkProof(proof, fails, "vr-560-black"),
                                Now + EyeReadSeconds + 2f,
                                ProofFault(proof)
                            )
                        );
                    }
                    // Latched while it holds: read after the sampling it has already let go.
                    guardBlack |= Rig.RigDriver.EyeGuardBlack;
                    clearSince =
                        !FadeClear ? -1f
                        : clearSince < 0f ? Now
                        : clearSince;
                    return !c.warping && clearSince >= 0f && Now - clearSince >= 0.5f;
                },
                6f,
                holders
            );
            if (!on)
                yield return Shot("vr-560-off");
            if (proof.Started)
                yield return AwaitDarkProof(proof, notes);
            var lim = on
                ? new FadeLimits
                {
                    Expected = true,
                    CloseWithin = 0.1f,
                    MinHold = 0.25f,
                    OpenWithin = 0.85f,
                    CoverJumps = true,
                }
                : new FadeLimits { Expected = false };
            var fail = FadeJudge.Judge(trace, triggerAt, lim, out var note);
            notes.Add(pass + ": " + note + "; " + HolderNote(holders));
            if (guardBlack)
            {
                // The guard's black is not the warp fade: neither pass can be judged from this spot.
                SetupFailed(
                    $"{pass}: the eye guard held black after the warp (eye in rock at the destination); {note}; {HolderNote(holders)}"
                );
                yield break;
            }
            if (fail != null)
                fails.Add(pass + ": " + fail);
        }
        cfg.FadeOnWarp.Value = was;
        yield return FullFadeAB(fails, notes);
        Conclude(fails, notes);
    }

    /// <summary>Most (m) the view may leave the body over vr.560c's level warp: the fault is the full 0.15 m.</summary>
    const float ShortWarpAsideMax = 0.10f;

    /// <summary>The same for its warp 1 m up: the view's follow lags a fall by up to 0.1 m (RigDriver), the fault is
    /// the whole drop.</summary>
    const float ShortWarpUpMax = 0.35f;

    /// <summary>
    /// <c>vr.560c-short-warp</c> (#472): over a warp too short for the warp fade the view stays with the body. The game
    /// keeps its stand-in on the target for about 0.6 s after the move (<c>Character.VirtualCenter</c>, decomp
    /// Character.cs:258-270), yet moves nothing within 0.2 m of it (:1954), and the body can fall off it meanwhile: a
    /// view that rode the stand-in hung there, then slid back. Warps 0.15 m aside, then 1 m up, and reads the head
    /// against the body at the end of each frame from 0.1 s after the move began (<c>timeLastWarped</c>, :1948).
    /// </summary>
    IEnumerator ShortWarpStep()
    {
        Recover();
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (c == null || rig == null || rig.Head == null)
        {
            SetupFailed("no character or rig");
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        var endOfFrame = new WaitForEndOfFrame();
        yield return WaitFor(() => !c.warping && c.data.isGrounded, 3f);
        foreach (bool up in new[] { false, true })
        {
            string pass = up ? "1 m up" : "0.15 m aside";
            float limit = up ? ShortWarpUpMax : ShortWarpAsideMax;
            // No lean owed: a warp places the view with none, which would read as the view leaving the body.
            yield return RecenterHead(rig);
            yield return endOfFrame;
            var start = c.Center;
            var rest = rig.Head.position - start;
            float stamp = c.timeLastWarped;
            var target = start + (up ? Vector3.up : Flat(rig.Head.right) * 0.15f);
            if (!SandboxActions.Warp(c, target))
            {
                SetupFailed("the warp was refused (not the master client)");
                yield break;
            }
            float worst = 0f;
            float worstAt = 0f;
            float moved = 0f;
            float fade = 0f;
            float reachedAt = -1f;
            float landedAt = -1f;
            float landedOff = 0f;
            Vector3? viewFrom = null;
            float viewLevel = 0f;
            float endedAt = -1f;
            float until = Now + 4f;
            while (Now < until && (endedAt < 0f || Now - endedAt < 0.5f))
            {
                yield return endOfFrame;
                var body = c.Center;
                var head = rig.Head.position;
                fade = Mathf.Max(fade, VRFade.Target);
                moved = Mathf.Max(moved, Vector3.Distance(body, start));
                if (c.timeLastWarped <= stamp)
                    continue;
                if (!c.warping && endedAt < 0f)
                    endedAt = Now;
                float since = Time.time - c.timeLastWarped;
                if (reachedAt < 0f && Vector3.Distance(body, target) <= 0.25f)
                    reachedAt = since;
                if (up && moved > 0.5f && landedAt < 0f && body.y - start.y <= 0.1f)
                {
                    landedAt = since;
                    landedOff = FlatDistance(body, target);
                }
                // Two physics steps: the move and its drawing. Before that the view leads the body on purpose.
                if (since >= 0.04f)
                {
                    viewFrom ??= head;
                    viewLevel = Mathf.Max(viewLevel, FlatDistance(head, viewFrom.Value));
                }
                if (since < 0.1f)
                    continue;
                var off = head - body - rest;
                if (!up)
                    off.y = 0f;
                if (off.magnitude > worst)
                {
                    worst = off.magnitude;
                    worstAt = since;
                }
            }
            if (endedAt < 0f)
            {
                SetupFailed(
                    $"{pass}: the warp never {(c.timeLastWarped > stamp ? "ended" : "started")} within 4 s"
                );
                yield break;
            }
            string reached =
                reachedAt < 0f
                    ? "never at the target"
                    : F($"at the target after {reachedAt:0.000} s");
            notes.Add(
                F(
                    $"{pass}: view off the body max {worst:0.000} m at {worstAt:0.00} s, body moved {moved:0.00} m, {reached}, fade target max {fade:0.00}"
                )
            );
            if (up)
            {
                string landed =
                    landedAt < 0f
                        ? "body not back down"
                        : F(
                            $"body down after {landedAt:0.00} s, {landedOff:0.000} m level from the target"
                        );
                notes.Add(
                    F($"{pass}: {landed}, view moved {viewLevel:0.000} m level from 0.04 s on")
                );
                // A body that never went up cannot show the fault.
                if (moved <= 0.5f)
                {
                    SetupFailed(string.Join("; ", notes));
                    yield break;
                }
            }
            if (worst > limit)
                fails.Add(
                    F(
                        $"{pass}: the view was {worst:0.000} m off the body {worstAt:0.00} s after the warp's move > {limit:0.00} m"
                    )
                );
        }
        Conclude(fails, notes);
    }

    /// <summary>vr.560's before and after at a full fade of its own (#234). The eyes are read once with
    /// post-processing kept, with the frame census listening (the head camera's render-graph passes and its active
    /// volume components go to the log: what runs over the black), then once as the product draws it. A red floor that
    /// stays with post off is not the post stack. Then, on a clear frame, the head camera must have its
    /// post-processing back as it was.</summary>
    IEnumerator FullFadeAB(List<string> fails, List<string> notes)
    {
        var display = XRRuntimeInfo.Display;
        var cam = VRRig.Instance != null ? VRRig.Instance.HeadCamera : null;
        int passes = display != null ? display.GetRenderPassCount() : 0;
        if (
            cam == null
            || passes == 0
            || !cam.TryGetComponent(out UniversalAdditionalCameraData data)
        )
        {
            notes.Add(
                "A/B at full fade: not checked, no head camera with URP data or no XR display"
            );
            yield break;
        }
        bool postBefore = data.renderPostProcessing;
        var owner = new object();
        var kept = new EyeImages(passes);
        var off = new EyeImages(passes);
        // Also at the step's end: a timeout that stops this coroutine must not leave the product's fix off.
        bodyRestore += () =>
        {
            FrameCensus.Stop();
            FadeSphere.KeepPostForTest = false;
            VRFade.Clear(owner);
        };
        try
        {
            VRFade.Set(owner, 1f);
            FadeSphere.KeepPostForTest = true;
            FrameCensus.Start();
            yield return ReadEyes(cam, display, kept, faded: true);
            FrameCensus.Stop();
            foreach (var pair in FrameCensus.Graphs)
                if (pair.Key.StartsWith(cam.name, StringComparison.Ordinal))
                    Plugin.Log.LogInfo($"[selftest] vr.560 full fade, post kept: graph {pair.Key}");
            CensusVolumes();
            FadeSphere.KeepPostForTest = false;
            yield return ReadEyes(cam, display, off, faded: true);
        }
        finally
        {
            FrameCensus.Stop();
            FadeSphere.KeepPostForTest = false;
            VRFade.Clear(owner);
        }
        static string Read(EyeImages eyes)
        {
            if (eyes.Problem != null || eyes.Pixels[0] == null)
                return "not read (" + (eyes.Problem ?? "no left eye") + ")";
            var (r, g, b) = DrawnPixels.MeanColour(eyes.Pixels[0]);
            return $"({r}, {g}, {b}), post {(eyes.PostOff ? "off" : "kept")}";
        }
        notes.Add($"A/B at full fade: post kept {Read(kept)}; post off {Read(off)}");
        if (off.Problem == null && off.Pixels[0] != null && !off.PostOff)
            notes.Add(
                "A/B at full fade: post was not dropped for the second read (wall cue up, or post already off)"
            );
        else if (
            off.Problem == null
            && off.Pixels[0] != null
            && !DrawnPixels.MeanBlack(DrawnPixels.MeanColour(off.Pixels[0]))
        )
            fails.Add(
                "A/B at full fade: the floor stays with post off, so it is not the post stack"
            );
        yield return WaitFor(() => FadeClear, 2f);
        yield return null;
        if (!FadeClear)
            notes.Add(
                $"post-processing after the full fade: not checked, the view stays dark ({VRFade.Holder})"
            );
        else if (data.renderPostProcessing != postBefore || FadeSphere.PostOff)
            fails.Add(
                $"post-processing not back after the full fade: head camera {data.renderPostProcessing} (was {postBefore}), dropped this frame {FadeSphere.PostOff}"
            );
    }

    /// <summary>A warp target along <paramref name="dir"/> (flat), searched from <paramref name="far"/> in to
    /// <paramref name="near"/> m in 0.5 m steps: ground at least 3 m from the body with the eye landing in the open.
    /// <paramref name="blocked"/> counts the spots that put the eye in rock. Shared by vr.560 and vr.560b.</summary>
    static bool WarpSpot(
        Character c,
        VRRig rig,
        Vector3 dir,
        float far,
        float near,
        out Vector3 stand,
        out int blocked
    )
    {
        stand = default;
        blocked = 0;
        for (float d = far; d >= near; d -= 0.5f)
        {
            var over = c.Center + dir * d + Vector3.up * 4f;
            if (
                !Terrain(over, Vector3.down, 12f, out var hit)
                || Vector3.Distance(hit.point, c.Center) < 3f
            )
                continue;
            // The eye must land in the open: the first runs' spot put it inside a palm, and the eye guard's black
            // (RigDriver.EyeInside, the guard's own test) read as a warp fade with the setting off.
            var at = hit.point + Vector3.up * 0.1f;
            var eyeThere = CentreOver(c, at) + (rig.Head.position - c.Center);
            if (
                Rig.RigDriver.EyeInside(eyeThere)
                || Physics.Linecast(
                    CentreOver(c, at),
                    eyeThere,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
            {
                blocked++;
                continue;
            }
            stand = at;
            return true;
        }
        return false;
    }

    /// <summary>
    /// vr.561: what <see cref="WatchBeach"/> saw of the run-start wake-up (<c>Character.StartPassedOutOnTheBeach</c>,
    /// decomp Character.cs:2080, reported to <see cref="RunFlowRuntime.OnBeachWakeup"/>): every frame from the wake's
    /// start while the body lies on the sand is under the loading room or black, and the view opens within the beach
    /// channel's 1.5 s fade-in plus 1 s of the end, or of the loading room going down when that comes later (vr.05 holds the room to its own limit). No pixel proof: the room, not black, covers most of it.
    /// </summary>
    IEnumerator BeachWakeupCheck()
    {
        if (!beachWatching && !beachWatchDone)
        {
            Fail("the beach watch never started");
            yield break;
        }
        yield return WaitFor(() => beachWatchDone, 30f);
        if (!beachWatchDone)
        {
            beachWatching = false;
            Fail("beach watch still running; " + beachWatchEnd);
            yield break;
        }
        var mode =
            RunFlowFeature.Settings != null
                ? RunFlowFeature.Settings.BeachWakeup.Value
                : BeachWakeupMode.Fade;
        if (mode != BeachWakeupMode.Fade)
        {
            stepSkip = $"UI.RunFlow.BeachWakeup is {mode}: the load already ran";
            yield break;
        }
        if (beachError != null)
        {
            Fail("beach watch " + beachError);
            yield break;
        }
        if (beachWatchEnd == "no load seen")
        {
            Fail("no level load seen by the beach watch");
            yield break;
        }
        if (!beachWakeSeen)
        {
            Fail(
                "no beach wake-up seen within 10 s of the load end (OnBeachWakeup never ran); watch ended: "
                    + beachWatchEnd
            );
            yield break;
        }
        // The room can outlast the wake by the rest of the flight clip.
        float roomAfter =
            beachRoomDownAt >= 0f && beachTrace.BusyEndAt >= 0f
                ? Mathf.Max(0f, beachRoomDownAt - beachTrace.BusyEndAt)
                : 0f;
        var fail = FadeJudge.Judge(
            beachTrace,
            beachWakeAt,
            new FadeLimits
            {
                Expected = true,
                CloseWithin = 60f,
                MinHold = 0f,
                // From the later of the wake's end and the room going down.
                OpenWithin = 2.5f + roomAfter,
                CoverBusy = true,
            },
            out var judged
        );
        if (
            fail != null
            && beachTrace.BusyUncovered > 0
            && beachRoomDownAt >= 0f
            && beachUncoveredFirst >= beachRoomDownAt
            && beachUncoveredLast <= beachRoomDownAt + 0.5f
        )
            fail += F($" at the room-to-black handoff (min drawn {beachTrace.MinBusyDrawn:0.00})");
        var notes = new List<string>
        {
            judged,
            $"wake started {(beachWakeInLoad ? "inside the load" : "after the load")}, ended by {beachEndReason ?? "nothing (still hidden)"}",
            $"{beachPreWakeUncovered} load frames before the wake not yet black, not judged: ui.menu fades in to the room",
            $"{beachLyingAfter} lying frames after the wake ended, by design",
            F($"room down {roomAfter:0.0} s after the wake"),
            "watch ended: " + beachWatchEnd,
            "no pixel proof: the room, not black, covers most of the wake-up",
        };
        if (beachEndReason == "budget" && beachEndInRoom)
            notes.Add("no black hold: budget spent in the room");
        var all = string.Join("; ", notes);
        if (fail != null)
            Fail(fail + " | " + all);
        else
            stepNote = all;
    }

    /// <summary>Seconds with no portal call from the step before its rumble counts: RunFlowRuntime re-arms the world
    /// rumble after 1 s under 0.01 (RumbleRearm), and a portal pulse lasts 0.2 s.</summary>
    const float RumbleQuiet = 1.6f;

    /// <summary>
    /// vr.562: the summit portal's fade (<see cref="RunFlowRuntime.PortalProgress"/>) follows the hold progress
    /// within 0.02, clears the frame after a release or a finish, plays one world rumble over two ramps (none with
    /// <c>UI.RunFlow.ShakeHaptics</c> 0), and with <c>PortalFade</c> off is refused and stays clear.
    /// shortcut: the step calls PortalProgress as RunFlowPatches.PortalPatch would from PeakGatePortal.Update (decomp
    /// Peak/PeakGatePortal.cs:95), because the portal is live only in Nadir runs (vr.91 judges it there); upgrade
    /// when a portal can be placed offline.
    /// </summary>
    IEnumerator PortalFadeStep()
    {
        var live = Object.FindAnyObjectByType<PeakGatePortal>();
        if (live != null && live.isActiveAndEnabled)
        {
            stepSkip = "a live portal drives the fade; vr.91 judges it";
            yield break;
        }
        var cfg = RunFlowFeature.Settings;
        if (cfg == null)
        {
            SetupFailed("ui.runflow has no settings");
            yield break;
        }
        bool fadeWas = cfg.PortalFade.Value;
        float hapticsWas = cfg.ShakeHaptics.Value;
        bodyRestore += () =>
        {
            RunFlowRuntime.PortalProgress(0f, false);
            cfg.PortalFade.Value = fadeWas;
            cfg.ShakeHaptics.Value = hapticsWas;
        };
        var fails = new List<string>();
        var notes = new List<string>();
        float lastCall = Now;
        bool refused = false;
        float gap = 0f;
        bool shot = false;

        // Pass 1: PortalFade on, two ramps inside one rumble episode.
        cfg.PortalFade.Value = true;
        yield return WaitFor(() => Now - lastCall >= RumbleQuiet && FadeClear, 4f);
        if (!FadeClear)
        {
            Fail(
                F(
                    $"a fade was already on before the hold (drawn {FadeView.Alpha:0.00}, target {VRFade.Target:0.00})"
                )
            );
            yield break;
        }
        int rumbles = RunFlowRuntime.WorldRumbles;
        float t0 = Now;
        for (float t = 0f; t <= 1f; t = Now - t0)
        {
            float p = 0.8f * t;
            refused |= !RunFlowRuntime.PortalProgress(p, false);
            lastCall = Now;
            gap = Mathf.Max(gap, Mathf.Abs(VRFade.Target - p));
            yield return null;
        }
        RunFlowRuntime.PortalProgress(0f, false);
        lastCall = Now;
        yield return null;
        float afterRelease = VRFade.Target;
        // Within 1 s of the release, so the rumble has not re-armed and this ramp adds none.
        t0 = Now;
        for (float t = 0f; t <= 0.6f; t = Now - t0)
        {
            float p = 0.5f * t / 0.6f;
            refused |= !RunFlowRuntime.PortalProgress(p, false);
            lastCall = Now;
            gap = Mathf.Max(gap, Mathf.Abs(VRFade.Target - p));
            yield return null;
        }
        RunFlowRuntime.PortalProgress(0.5f, true);
        lastCall = Now;
        yield return null;
        float afterFinish = VRFade.Target;
        yield return null;
        int rose = RunFlowRuntime.WorldRumbles - rumbles;
        bool shaking = cfg.ShakeHaptics.Value > 0f;
        float gate = ComfortPolicy
            .Resolve(
                ComfortEvent.Shake,
                ComfortEventsConfig.Treatment(ComfortEvent.Shake),
                1f,
                ComfortEventsConfig.Intensity,
                ComfortEventsConfig.Haptics
            )
            .Haptic;
        notes.Add(
            F(
                $"on: follows within {gap:0.000}, {afterRelease:0.00} the frame after release, {afterFinish:0.00} after finish, world rumbles +{rose} (ShakeHaptics {cfg.ShakeHaptics.Value:0.00}, shake gate {gate:0.00})"
            )
        );
        if (refused)
            fails.Add("PortalProgress returned false with PortalFade on");
        if (gap > 0.02f)
            fails.Add(F($"the fade target strayed {gap:0.000} from the hold progress"));
        if (afterRelease > FadeTrace.Clear)
            fails.Add(F($"target {afterRelease:0.00} the frame after the release"));
        if (afterFinish > FadeTrace.Clear)
            fails.Add(F($"target {afterFinish:0.00} the frame after the finish"));
        if (rose != (shaking ? 1 : 0))
            fails.Add(
                F(
                    $"world rumbles +{rose} over two ramps, expected {(shaking ? 1 : 0)} (shake gate {gate:0.00})"
                )
            );

        // Pass 2: ShakeHaptics 0, no rumble.
        cfg.ShakeHaptics.Value = 0f;
        yield return WaitFor(() => Now - lastCall >= RumbleQuiet, 4f);
        rumbles = RunFlowRuntime.WorldRumbles;
        t0 = Now;
        for (float t = 0f; t <= 1f; t = Now - t0)
        {
            RunFlowRuntime.PortalProgress(0.8f * t, false);
            lastCall = Now;
            // Here, not in pass 1: a slow shot there would let the rumble re-arm between the calls.
            if (!shot && t >= 0.5f)
            {
                shot = true;
                yield return Shot("vr-562-hold");
                continue;
            }
            yield return null;
        }
        RunFlowRuntime.PortalProgress(0f, false);
        lastCall = Now;
        yield return null;
        yield return null;
        int quiet = RunFlowRuntime.WorldRumbles - rumbles;
        notes.Add($"ShakeHaptics 0: world rumbles +{quiet}");
        if (quiet != 0)
            fails.Add($"{quiet} world rumbles with ShakeHaptics 0");
        cfg.ShakeHaptics.Value = hapticsWas;

        // Pass 3: PortalFade off, refused and clear.
        cfg.PortalFade.Value = false;
        bool taken = RunFlowRuntime.PortalProgress(0.5f, false);
        float now = VRFade.Target;
        yield return null;
        float next = Mathf.Max(now, VRFade.Target);
        notes.Add(F($"off: {(taken ? "taken" : "refused")}, target {next:0.00}"));
        if (taken)
            fails.Add("PortalProgress returned true with PortalFade off");
        if (next > FadeTrace.Clear)
            fails.Add(F($"target {next:0.00} with PortalFade off"));
        cfg.PortalFade.Value = fadeWas;
        notes.Add(
            "shortcut: PortalProgress driven by the step, as the portal's Update patch would"
        );
        Conclude(fails, notes);
    }
}
