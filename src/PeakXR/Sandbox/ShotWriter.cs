using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using PeakXR.Core;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace PeakXR.Sandbox;

/// <summary>
/// Writes the self-test's screenshots as JPEG with one manifest line each (<see cref="ShotManifest"/>). A PNG of
/// every eye frame cost about 0.5 GB per VR run and stalled the frame it was encoded on, so the pixels come back
/// through <c>AsyncGPUReadback</c> into reused buffers and are flipped, scaled and encoded on a worker
/// (<c>ImageConversion.EncodeArrayToJPG</c> is thread-safe). <see cref="Pending"/> and <see cref="Queued"/> let the
/// caller wait for the disk before it quits. Shared as a source file by the MpObserver plugin: UnityEngine and
/// PeakXR.Core only.
/// </summary>
internal sealed class ShotWriter
{
    const int MaxSide = 1280;
    const int Quality = 80;

    readonly string dir;
    readonly string manifestPath;
    readonly Action<string> warn;
    readonly object gate = new();
    readonly List<(int Index, string Line)> lines = new();

    // Readback and downscale buffers: an eye's pixels and its half-size copy, a witness pair.
    readonly ShotBuffers buffers = new(4);
    int pending;
    int queued;
    int written;
    int errors;
    int seq;
    long bytes;
    RenderTexture screen;

    public ShotWriter(string dir, string manifestName, Action<string> warn)
    {
        this.dir = dir;
        manifestPath = Path.Combine(dir, manifestName);
        this.warn = warn;
    }

    /// <summary>
    /// Whether XR eye targets and screen captures come back top row first: where UV starts at the top (D3D, Vulkan,
    /// Metal) they are stored like the backbuffer, while the encoders take the bottom row first, so those images are
    /// flipped (DesktopMirror.Blit draws the eye upright by the same rule). A render texture Unity drew, such as the
    /// witness's, is already bottom row first.
    /// </summary>
    public static bool TopRowFirst => SystemInfo.graphicsUVStartsAtTop;

    /// <summary>Images on their way to disk (read back or being encoded).</summary>
    public int Pending => Volatile.Read(ref pending);

    /// <summary>Requests accepted by a caller and not yet handed to <see cref="FromTexture"/> or written as an error
    /// line (<see cref="Enqueued"/>, <see cref="Dequeued"/>).</summary>
    public int Queued => Volatile.Read(ref queued);

    /// <summary>Every image asked for and not written: the error lines so far plus the images still
    /// <see cref="Pending"/>.</summary>
    public int NotWritten => Volatile.Read(ref errors) + Pending;

    public int Written => Volatile.Read(ref written);

    public long Bytes => Interlocked.Read(ref bytes);

    public void Enqueued() => Interlocked.Increment(ref queued);

    public void Dequeued() => Interlocked.Decrement(ref queued);

    /// <summary>The fields every line starts with, read on the main thread at capture time.</summary>
    public static JsonLine Meta(int stepIndex, string step, string tag, string view) =>
        new JsonLine()
            .Num("stepIndex", stepIndex)
            .Str("step", step)
            .Str("tag", tag)
            .Str("view", view)
            .Num("t", Time.realtimeSinceStartup)
            .Num("unix", (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds)
            .Num("frame", Time.frameCount);

    /// <summary><c>{pos, fwd, fov}</c> of a camera, for the <c>cam</c> field.</summary>
    public static string Cam(Camera cam)
    {
        if (cam == null)
            return null;
        var t = cam.transform;
        var p = t.position;
        var f = t.forward;
        return new JsonLine()
            .Vec("pos", p.x, p.y, p.z)
            .Vec("fwd", f.x, f.y, f.z)
            .Num("fov", cam.fieldOfView)
            .ToString();
    }

    /// <summary>One image for one manifest line, as the overload for several.</summary>
    public string FromTexture(
        Texture src,
        bool flipRows,
        string file,
        int stepIndex,
        JsonLine meta
    ) =>
        FromTexture(
            src,
            flipRows,
            null,
            new List<(string, int, JsonLine)> { (file, stepIndex, meta) }
        );

    /// <summary>
    /// Reads <paramref name="region"/> of layer 0 of <paramref name="src"/> (null: all of it, in the texture's own row
    /// order) back once and writes it as every target's file, so the requests one frame serves share one capture.
    /// Each target's manifest line (its meta plus <c>file</c>, or <c>error</c>) is appended once the file is on disk
    /// or the capture failed. The targets belong to the writer after this call. Returns the error when the capture
    /// failed at once, else null; a later failure goes to the manifest only. Main thread.
    /// </summary>
    public string FromTexture(
        Texture src,
        bool flipRows,
        RectInt? region,
        List<(string File, int StepIndex, JsonLine Meta)> targets
    )
    {
        Interlocked.Add(ref pending, targets.Count);
        string error =
            !SystemInfo.supportsAsyncGPUReadback ? "no AsyncGPUReadback"
            : src == null ? "no texture"
            : null;
        if (error == null)
        {
            var r = region ?? new RectInt(0, 0, src.width, src.height);
            try
            {
                AsyncGPUReadback.Request(
                    src,
                    0,
                    r.x,
                    r.width,
                    r.y,
                    r.height,
                    0,
                    1,
                    TextureFormat.RGBA32,
                    request => OnReadback(request, flipRows, targets)
                );
                return null;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                error = "readback: " + e.Message;
            }
        }
        Failed(targets, error);
        return error;
    }

    void OnReadback(
        AsyncGPUReadbackRequest request,
        bool flipRows,
        List<(string File, int StepIndex, JsonLine Meta)> targets
    )
    {
        byte[] pixels = null;
        // A throw here reaches Unity's log as an exception, which would fail the running step.
        try
        {
            if (request.hasError)
            {
                Failed(targets, "readback failed");
                return;
            }
            // The data is only valid inside this callback.
            var data = request.GetData<byte>();
            pixels = buffers.Rent(data.Length);
            data.CopyTo(pixels);
            var px = pixels;
            int w = request.width;
            int h = request.height;
            ThreadPool.QueueUserWorkItem(_ => Encode(px, w, h, flipRows, targets));
            pixels = null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Failed(targets, "readback: " + e.Message);
        }
        finally
        {
            buffers.Return(pixels);
        }
    }

    void Encode(
        byte[] pixels,
        int w,
        int h,
        bool flipRows,
        List<(string File, int StepIndex, JsonLine Meta)> targets
    )
    {
        byte[] small = null;
        int done = 0;
        int released = 0;
        try
        {
            if (flipRows)
                ShotImage.FlipRows(pixels, w, h);
            int factor = ShotImage.Factor(w, h, MaxSide);
            if (factor > 1)
                small = buffers.Rent(w / factor * (h / factor) * 4);
            var image = ShotImage.Downscale(pixels, w, h, factor, out int sw, out int sh, small);
            var jpg = ImageConversion.EncodeArrayToJPG(
                image,
                GraphicsFormat.R8G8B8A8_UNorm,
                (uint)sw,
                (uint)sh,
                0,
                Quality
            );
            for (; done < targets.Count; done++)
            {
                var (file, stepIndex, meta) = targets[done];
                File.WriteAllBytes(Path.Combine(dir, file), jpg);
                Interlocked.Increment(ref written);
                Interlocked.Add(ref bytes, jpg.Length);
                AppendLine(stepIndex, meta.Str("file", file).Num("w", sw).Num("h", sh));
            }
        }
        catch (Exception e)
        {
            // A worker thread: nothing above catches this, and one lost picture must not end the run. Out of Pending
            // before the error lines count, so NotWritten never counts one image twice.
            released = targets.Count - done;
            Interlocked.Add(ref pending, -released);
            for (; done < targets.Count; done++)
                AppendError(targets[done].StepIndex, targets[done].Meta, "encode: " + e.Message);
        }
        finally
        {
            buffers.Return(pixels);
            buffers.Return(small);
            Interlocked.Add(ref pending, released - targets.Count);
        }
    }

    /// <summary>An error line for each of <paramref name="targets"/>, which leave <see cref="Pending"/>.</summary>
    void Failed(List<(string File, int StepIndex, JsonLine Meta)> targets, string error)
    {
        // Out of Pending first, so NotWritten never counts one image twice.
        Interlocked.Add(ref pending, -targets.Count);
        foreach (var (_, stepIndex, meta) in targets)
            AppendError(stepIndex, meta, error);
    }

    /// <summary>Appends <paramref name="meta"/> with its <c>seq</c> as a manifest line. Any thread.</summary>
    public void AppendLine(int stepIndex, JsonLine meta)
    {
        lock (gate)
        {
            var line = meta.Num("seq", ++seq).ToString();
            lines.Add((stepIndex, line));
            try
            {
                File.AppendAllText(manifestPath, line + "\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                warn?.Invoke("[selftest] shot manifest not written: " + e.Message);
            }
        }
    }

    /// <summary>The manifest line of an image not written (<c>file: null</c> and <paramref name="error"/>), counted
    /// in <see cref="NotWritten"/>. Any thread.</summary>
    public void AppendError(int stepIndex, JsonLine meta, string error)
    {
        Interlocked.Increment(ref errors);
        AppendLine(stepIndex, meta.Str("file", null).Str("error", error));
    }

    /// <summary>The screen as it is at the end of this frame (call after <c>WaitForEndOfFrame</c>), written as one
    /// file; returns the error when the capture failed at once.</summary>
    public string CaptureScreenNow(string file, int stepIndex, JsonLine meta) =>
        CaptureScreenNow(new List<(string, int, JsonLine)> { (file, stepIndex, meta) });

    /// <summary>The screen as it is at the end of this frame, one capture for every target, as
    /// <c>FromTexture</c>.</summary>
    public string CaptureScreenNow(List<(string File, int StepIndex, JsonLine Meta)> targets)
    {
        int w = Screen.width;
        int h = Screen.height;
        if (w <= 0 || h <= 0)
        {
            foreach (var (_, stepIndex, meta) in targets)
                AppendError(stepIndex, meta, "no screen");
            return "no screen";
        }
        if (screen == null || screen.width != w || screen.height != h)
        {
            Release();
            screen = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32)
            {
                name = "PeakXR.Shot",
            };
            screen.Create();
        }
        ScreenCapture.CaptureScreenshotIntoRenderTexture(screen);
        return FromTexture(screen, TopRowFirst, null, targets);
    }

    /// <summary>Waits until nothing is pending or queued, or <paramref name="seconds"/> pass.</summary>
    public IEnumerator Drain(float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Pending + Queued > 0 && Time.realtimeSinceStartup < end)
            yield return null;
    }

    /// <summary>Rewrites the manifest with each line passed through <paramref name="finish"/> (index, line).</summary>
    public void Rewrite(Func<int, string, string> finish)
    {
        lock (gate)
        {
            for (int i = 0; i < lines.Count; i++)
                lines[i] = (lines[i].Index, finish(lines[i].Index, lines[i].Line));
            var text = new System.Text.StringBuilder();
            foreach (var (_, line) in lines)
                text.Append(line).Append('\n');
            try
            {
                File.WriteAllText(manifestPath, text.ToString());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                warn?.Invoke("[selftest] shot manifest not rewritten: " + e.Message);
            }
        }
    }

    void Release()
    {
        if (screen == null)
            return;
        screen.Release();
        UnityEngine.Object.Destroy(screen);
        screen = null;
    }

    /// <summary>Frees the screen texture. Not IDisposable: a MonoBehaviour owner would then have to be (CA1001).</summary>
    public void Destroy() => Release();
}
