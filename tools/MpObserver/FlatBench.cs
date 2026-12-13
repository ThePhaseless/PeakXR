using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using PeakXR.Core;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace MpObserver;

/// <summary>
/// The flat frame-time bench (tools/flat-bench.sh): the same plugin runs with and without PeakXR installed, so what it
/// costs is in both. It presses the title's Play Solo, lets the scout stand where it spawned in the airport, takes the
/// frame caps off and records <see cref="MeasureSeconds"/> of frame times, then quits. It moves nothing and asks
/// BepInEx only whether PeakXR is there, to say which side this launch was.
/// </summary>
internal sealed class FlatBench : MonoBehaviour
{
    public const string Flag = "-flatbench";

    /// <summary>In BepInEx/: one frame time (ms) a line, and the line the script reads the launch from.</summary>
    const string FramesFile = "flat-bench.csv";
    const string ResultFile = "flat-bench.json";

    const float TitleSettle = 5f;
    const float LoadSeconds = 170f;

    /// <summary>Shaders of the view compile and the arrival settles; not measured.</summary>
    const float AirportSettle = 45f;
    const float MeasureSeconds = 40f;

    const float GpuScale = 0.25f;

    /// <summary>40 s at 2500 fps; a faster run stops early.</summary>
    const int MaxFrames = 100_000;

    readonly float[] frames = new float[MaxFrames];
    int count;
    long last;
    bool measuring;

    void Update()
    {
        if (!measuring)
            return;
        long now = Stopwatch.GetTimestamp();
        if (last != 0 && count < MaxFrames)
            frames[count++] = (float)((now - last) * 1000.0 / Stopwatch.Frequency);
        last = now;
    }

    IEnumerator Start()
    {
        MainMenu menu;
        while ((menu = FindAnyObjectByType<MainMenu>()) == null || LoadingScreenHandler.loading)
            yield return null;
        float title = Time.realtimeSinceStartup;
        yield return new WaitForSecondsRealtime(TitleSettle);
        menu.playSoloButton.onClick.Invoke();
        float end = Time.realtimeSinceStartup + LoadSeconds;
        while (!InAirport())
        {
            if (Time.realtimeSinceStartup > end)
            {
                Finish(new JsonLine().Str("error", $"no airport in {LoadSeconds:0} s"));
                yield break;
            }
            yield return null;
        }
        yield return new WaitForSecondsRealtime(AirportSettle);

        // LimitFrameRate.cs:9 caps at 144 on a scene's start, FPSCapSetting.cs:10 at the player's setting.
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        // A mod costs CPU time: with the GPU as the limit it would not show. The CPU's work stays the same.
        if (UniversalRenderPipeline.asset != null)
            UniversalRenderPipeline.asset.renderScale = GpuScale;
        yield return new WaitForSecondsRealtime(1f);
        int collections = GC.CollectionCount(0);
        measuring = true;
        yield return new WaitForSecondsRealtime(MeasureSeconds);
        measuring = false;

        var c = Character.localCharacter;
        var at = c != null ? c.Center : Vector3.zero;
        var look = c != null ? c.data.lookValues : Vector2.zero;
        var text = new StringBuilder(count * 8);
        for (int i = 0; i < count; i++)
            text.Append(frames[i].ToString("0.0000", CultureInfo.InvariantCulture)).Append('\n');
        File.WriteAllText(Path.Combine(Paths.BepInExRootPath, FramesFile), text.ToString());
        Finish(
            new JsonLine()
                .Bool("mod", Chainloader.PluginInfos.ContainsKey("com.thephaseless.peakxr"))
                .Num("frames", count)
                .Num("title_s", title)
                .Num("collections", GC.CollectionCount(0) - collections)
                .Vec("at", at.x, at.y, at.z)
                .Vec("look", look.x, look.y, 0f)
                .Num("width", Screen.width)
                .Num("height", Screen.height)
                .Num("cap", Application.targetFrameRate)
                .Num("vsync", QualitySettings.vSyncCount)
                .Num("scouts", Character.AllCharacters.Count)
                .Str("gpu", SystemInfo.graphicsDeviceName)
                .Str("api", SystemInfo.graphicsDeviceType.ToString())
                .Bool("incremental_gc", UnityEngine.Scripting.GarbageCollector.isIncremental)
        );
    }

    static bool InAirport() =>
        SceneManager.GetActiveScene().name.Contains("Airport", StringComparison.Ordinal)
        && !LoadingScreenHandler.loading
        && Character.localCharacter != null;

    static void Finish(JsonLine result)
    {
        File.WriteAllText(Path.Combine(Paths.BepInExRootPath, ResultFile), result + "\n");
        Application.Quit();
    }
}
