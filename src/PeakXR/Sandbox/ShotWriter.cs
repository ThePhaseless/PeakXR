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
/// through <c>AsyncGPUReadback</c> and are flipped, scaled and encoded on a worker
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
    int pending;
    int queued;
    int written;
    int seq;
    long bytes;
    RenderTexture screen;

    public ShotWriter(string dir, string manifestName, Action<string> warn)
    {
        this.dir = dir;
        manifestPath = Path.Combine(dir, manifestName);
        this.warn = warn;
    }

    /// <summary>Readbacks and encodes in flight.</summary>
    public int Pending => Volatile.Read(ref pending);

    /// <summary>Requests accepted by a caller and not yet handed to <see cref="FromTexture"/> or written as an error
    /// line (<see cref="Enqueued"/>, <see cref="Dequeued"/>).</summary>
    public int Queued => Volatile.Read(ref queued);

    /// <summary>Readbacks still pending when <see cref="Drain"/> gave up.</summary>
    public int NotWritten { get; private set; }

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

    /// <summary>
    /// Reads layer <paramref name="layer"/> of <paramref name="src"/> back and writes it as
    /// <paramref name="file"/>; the manifest line (<paramref name="meta"/> plus <c>file</c>, or <c>error</c>) is
    /// appended once the file is on disk or the capture failed. <paramref name="meta"/> belongs to the writer after
    /// this call. Main thread.
    /// </summary>
    public void FromTexture(
        Texture src,
        int layer,
        bool flipRows,
        string file,
        int stepIndex,
        JsonLine meta
    )
    {
        if (!SystemInfo.supportsAsyncGPUReadback)
        {
            AppendLine(stepIndex, meta.Str("file", null).Str("error", "no AsyncGPUReadback"));
            return;
        }
        if (src == null)
        {
            AppendLine(stepIndex, meta.Str("file", null).Str("error", "no texture"));
            return;
        }
        Interlocked.Increment(ref pending);
        try
        {
            AsyncGPUReadback.Request(
                src,
                0,
                TextureFormat.RGBA32,
                request => OnReadback(request, layer, flipRows, file, stepIndex, meta)
            );
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            Interlocked.Decrement(ref pending);
            AppendLine(stepIndex, meta.Str("file", null).Str("error", "readback: " + e.Message));
        }
    }

    void OnReadback(
        AsyncGPUReadbackRequest request,
        int layer,
        bool flipRows,
        string file,
        int stepIndex,
        JsonLine meta
    )
    {
        if (request.hasError)
        {
            Interlocked.Decrement(ref pending);
            AppendLine(stepIndex, meta.Str("file", null).Str("error", "readback failed"));
            return;
        }
        // The data is only valid inside this callback.
        var pixels = request.GetData<byte>(Mathf.Min(layer, request.layerCount - 1)).ToArray();
        int w = request.width;
        int h = request.height;
        ThreadPool.QueueUserWorkItem(_ => Encode(pixels, w, h, flipRows, file, stepIndex, meta));
    }

    void Encode(
        byte[] pixels,
        int w,
        int h,
        bool flipRows,
        string file,
        int stepIndex,
        JsonLine meta
    )
    {
        try
        {
            if (flipRows)
                ShotImage.FlipRows(pixels, w, h);
            var small = ShotImage.Downscale(
                pixels,
                w,
                h,
                ShotImage.Factor(w, h, MaxSide),
                out int sw,
                out int sh
            );
            var jpg = ImageConversion.EncodeArrayToJPG(
                small,
                GraphicsFormat.R8G8B8A8_UNorm,
                (uint)sw,
                (uint)sh,
                0,
                Quality
            );
            File.WriteAllBytes(Path.Combine(dir, file), jpg);
            Interlocked.Increment(ref written);
            Interlocked.Add(ref bytes, jpg.Length);
            AppendLine(stepIndex, meta.Str("file", file).Num("w", sw).Num("h", sh));
        }
        catch (Exception e)
        {
            // A worker thread: nothing above catches this, and one lost picture must not end the run.
            AppendLine(stepIndex, meta.Str("file", null).Str("error", "encode: " + e.Message));
        }
        finally
        {
            Interlocked.Decrement(ref pending);
        }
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

    /// <summary>The screen as it is at the end of this frame (call after <c>WaitForEndOfFrame</c>), written like
    /// <see cref="FromTexture"/>.</summary>
    public void CaptureScreenNow(string file, int stepIndex, JsonLine meta)
    {
        int w = Screen.width;
        int h = Screen.height;
        if (w <= 0 || h <= 0)
        {
            AppendLine(stepIndex, meta.Str("file", null).Str("error", "no screen"));
            return;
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
        FromTexture(screen, 0, SystemInfo.graphicsUVStartsAtTop, file, stepIndex, meta);
    }

    /// <summary>Waits until nothing is pending or queued, or <paramref name="seconds"/> pass; then
    /// <see cref="NotWritten"/> holds the readbacks left.</summary>
    public IEnumerator Drain(float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Pending + Queued > 0 && Time.realtimeSinceStartup < end)
            yield return null;
        NotWritten = Pending;
    }

    /// <summary>A copy of every manifest line so far, with its step index.</summary>
    public List<(int Index, string Line)> Lines()
    {
        lock (gate)
            return new List<(int, string)>(lines);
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
