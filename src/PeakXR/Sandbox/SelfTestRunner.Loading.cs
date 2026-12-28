using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Peak.Network;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Render;
using PeakXR.UI.Common;
using PeakXR.UI.Menu;
using PeakXR.VR;
using Photon.Pun;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>
/// The loading space's looks in the headset: the boot splash with its particles (<c>vr.05c</c>, watched from the
/// runner's start because the splash is over before any step runs), every loading screen kind opened on the beach
/// (<c>vr.05b</c>) and the leaving void before a synchronous scene load (<c>vr.541</c>).
/// </summary>
internal sealed partial class SelfTestRunner
{
    // Clip times of the splash shots: before, during and after Logo Combine's burst.
    static readonly float[] SplashShotTimes = { 3f, 4f, 6f };
    static readonly float[] ShortHoldShots = { 2.5f };

    // The flight globe's width from the eye on master a6181135: 2000 units at 0.000906 m per unit, 3.40 m away
    // (the Earth's layer pushed 0.36 m back, risen 0.54 m above the eye), about 29.8 degrees.
    const float MasterGlobeDegrees = 29.8f;
    static readonly float[] PlaneHoldShots = { 2f, 5f, 6.5f };
    static readonly string[] SplashShotTags =
    {
        "vr-05c-splash-before",
        "vr-05c-splash-burst",
        "vr-05c-splash-after",
    };

    bool splashFound;
    bool splashWatching;
    string splashError;
    string splashClock;
    int splashVrFrames;
    int splashShownFrames;
    int splashShots;
    int splashCamMask = -1;
    float splashLuma = -1f;
    float splashRingDegrees;
    float splashRingClear = float.MaxValue,
        splashArtDeg = -90f,
        splashRingTopDeg,
        splashArtClip;
    string splashArtName = "none";
    int splashInked;
    ParticleSystemRenderer[] splashRenderers;
    int[] splashVisible;

    /// <summary>Watches the boot splash for vr.05c in its own coroutine; started before the script, after the
    /// filter is parsed.</summary>
    void StartSplashWatch()
    {
        splashWatching = true;
        StartCoroutine(
            Guard(
                WatchSplash(),
                Now + 30f,
                e =>
                {
                    splashError = e == null ? "timeout" : $"{e.GetType().Name}: {e.Message}";
                    splashWatching = false;
                }
            )
        );
    }

    /// <summary>While the Pretitle scene plays (Pretitle.cs:16): which splash particle renderers draw through the
    /// loading camera, three shots at fixed clip times, and the void's luma once the cream is up.</summary>
    IEnumerator WatchSplash()
    {
        Pretitle pretitle;
        // Pretitle is scene 0: a later active scene means the splash is over.
        while ((pretitle = FindAnyObjectByType<Pretitle>()) == null)
        {
            if (SceneManager.GetActiveScene().buildIndex > 0)
            {
                splashWatching = false;
                yield break;
            }
            yield return null;
        }
        splashFound = true;
        var renderers = new List<ParticleSystemRenderer>();
        foreach (var root in pretitle.gameObject.scene.GetRootGameObjects())
            renderers.AddRange(root.GetComponentsInChildren<ParticleSystemRenderer>(true));
        splashRenderers = renderers.ToArray();
        splashVisible = new int[splashRenderers.Length];
        var systems = new ParticleSystem[splashRenderers.Length];
        for (int i = 0; i < systems.Length; i++)
            systems[i] = splashRenderers[i].GetComponent<ParticleSystem>();
        var splashCam = pretitle.GetComponentInChildren<Camera>(true);
        var sequence = FindAnyObjectByType<LogoCombineSequence>();
        var anim = sequence != null ? sequence.GetComponentInParent<Animator>() : null;
        if (anim == null && sequence != null)
            anim = sequence.GetComponentInChildren<Animator>();
        splashClock = anim != null ? $"Animator '{anim.name}'" : "seconds since Pretitle was seen";
        float seen = Now;
        int nextShot = 0;
        LoadingSpace space = null;
        while (pretitle != null && splashWatching)
        {
            float clip = Now - seen;
            if (anim != null && anim.isActiveAndEnabled)
            {
                var state = anim.GetCurrentAnimatorStateInfo(0);
                clip = state.normalizedTime * state.length;
            }
            if (space == null)
                space = FindAnyObjectByType<LoadingSpace>();
            bool vr = VRSession.Active;
            if (vr)
                splashVrFrames++;
            if (vr && space != null && space.Shown && space.Look == LoadingLook.Splash)
            {
                splashShownFrames++;
                var eye = space.Camera.transform.position;
                var ringDeg = space.RingDegrees(eye, skip: true);
                splashRingDegrees = Mathf.Max(splashRingDegrees, ringDeg);
                // The resting logo, from 5 s on: the burst before it flashes a big star glow for a moment.
                if (ringDeg > 0f && clip >= SplashRestSeconds)
                {
                    space.SkipRingClearance(eye, out var art, out var top, out var lowest);
                    splashRingClear = Mathf.Min(splashRingClear, top - art);
                    splashRingTopDeg = top;
                    if (art > splashArtDeg)
                    {
                        splashArtDeg = art;
                        splashArtClip = clip;
                        splashArtName =
                            lowest != null
                                ? $"'{lowest.name}' {lowest.GetType().Name} rect {lowest.rectTransform.rect.size} a {lowest.color.a * lowest.canvasRenderer.GetInheritedAlpha():0.00} sprite '{(lowest is Image { sprite: { } sp } ? sp.name : "-")}'"
                                : "none";
                    }
                }
                if (splashCam != null)
                    splashCamMask = splashCam.cullingMask;
                splashInked = Mathf.Max(splashInked, space.InkedCount);
                int mask = space.Camera.cullingMask;
                for (int i = 0; i < splashRenderers.Length; i++)
                {
                    var r = splashRenderers[i];
                    var ps = systems[i];
                    if (
                        r != null
                        && ps != null
                        && ps.particleCount > 0
                        && r.enabled
                        && r.isVisible
                        && (mask & (1 << r.gameObject.layer)) != 0
                    )
                        splashVisible[i]++;
                }
                if (splashLuma < 0f && clip >= SplashShotTimes[2])
                {
                    var c = space.Camera.backgroundColor;
                    splashLuma = LoadingLooks.Luma(new Rgba(c.r, c.g, c.b, c.a));
                }
            }
            while (nextShot < SplashShotTimes.Length && clip >= SplashShotTimes[nextShot])
            {
                if (vr)
                {
                    EnqueueShot(SplashShotTags[nextShot]);
                    splashShots++;
                }
                nextShot++;
            }
            // Past the last shot time with no splash look yet: it is not coming, so stop before the guard times out.
            if (nextShot == SplashShotTimes.Length && (splashLuma >= 0f || splashShownFrames == 0))
                break;
            yield return null;
        }
        splashWatching = false;
    }

    /// <summary>vr.05c: what <see cref="WatchSplash"/> saw. The splash particles must draw through the headset's
    /// loading camera, which stands in for the culled splash camera (LoadingSpace.CullSplash).</summary>
    IEnumerator SplashCheck()
    {
        yield return WaitFor(() => !splashWatching, 1.5f);
        splashWatching = false;
        int total = 0;
        var per = new StringBuilder();
        for (int i = 0; splashRenderers != null && i < splashRenderers.Length; i++)
        {
            total += splashVisible[i];
            per.Append(per.Length > 0 ? ", " : "")
                .Append(splashRenderers[i] != null ? splashRenderers[i].name : "gone")
                .Append(' ')
                .Append(splashVisible[i]);
        }
        var note =
            $"splash look shown {splashShownFrames} frames; particle frames through the loading camera: "
            + $"{(per.Length > 0 ? per.ToString() : "no particle systems")}; splash camera mask {splashCamMask}; "
            + $"shots {splashShots} (filed under the step running then); clock {splashClock ?? "none"}; "
            + $"void luma at 6 s {(splashLuma >= 0f ? F($"{splashLuma:0.00}") : "n/a")}, "
            + $"graphics inked {splashInked}, "
            + F(
                $"skip ring {splashRingDegrees:0.0} deg, its top {splashRingTopDeg:0.0} deg under the eye, "
            )
            + F(
                $"visible art down to {splashArtDeg:0.0} deg at {splashArtClip:0.0} s ({splashArtName}), "
            )
            + F($"least clearance {splashRingClear:0.0} deg");
        if (!splashFound)
            SetupSkip("the boot splash was over before the watch started");
        else if (!Setting("UI.Loading", "LoadingSpace", true))
            stepSkip = "UI.Loading.LoadingSpace is off; " + note;
        else if (splashVrFrames == 0)
            SetupSkip("VR came up after the boot splash; " + note);
        else if (splashError != null)
            Fail($"watch {splashError}; {note}");
        else if (splashShownFrames == 0)
            Fail("the loading space never showed the splash look: " + note);
        else if (total == 0)
            Fail("no splash particle rendered through the loading camera: " + note);
        else if (splashRingDegrees < MinRingDegrees)
            Fail(F($"the skip ring is under {MinRingDegrees:0.0} deg from the eye: ") + note);
        else if (splashRingClear < 0f)
            Fail("the skip ring covers the splash logo: " + note);
        else if (splashInked > 0)
            Fail(
                "the splash drew logos in the void's ink, not their own colour (the black merge hand showed grey, #421): "
                    + note
            );
        else if (splashLuma < 0f)
            Fail(
                "the void's luma was never taken: the splash look ended before 6 s into the clip: "
                    + note
            );
        else if (splashLuma < MinSplashVoidLuma)
            Fail(
                F(
                    $"the void is dark at 6 s (luma under {MinSplashVoidLuma:0.00}); flat shows its cream there (#421): "
                ) + note
            );
        else
            stepNote = note;
    }

    /// <summary>
    /// vr.05b: every loading screen kind opened on the beach through
    /// <c>LoadingScreenHandler.LoadWithoutDisablingQueue</c> (LoadingScreenHandler.cs:100: no scene change, Photon's
    /// queue keeps running; a null <c>runAfter</c> is guarded, LoadingScreen.cs:83), with a process that only
    /// waits. Each must show its look: Simple dark with a floor, White light with motes, Plane dark with the sky
    /// grid far off and the plane's orbit tilted.
    /// </summary>
    IEnumerator LoadingLooksCheck()
    {
        if (!Setting("UI.Loading", "LoadingSpace", true))
        {
            stepSkip = "UI.Loading.LoadingSpace is off";
            yield break;
        }
        var space = FindAnyObjectByType<LoadingSpace>();
        var handler = RetrievableResourceSingleton<LoadingScreenHandler>.Instance;
        if (space == null || handler == null)
        {
            Fail($"no {(space == null ? "LoadingSpace" : "LoadingScreenHandler")}");
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        bool moteSprite = PlaneHasBlurCircle(handler);
        yield return LoadingKind(
            space,
            handler,
            LoadingScreen.LoadingScreenType.Basic,
            LoadingLook.Simple,
            3f,
            ShortHoldShots,
            "vr-05b-simple",
            moteSprite,
            fails,
            notes
        );
        yield return LoadingKind(
            space,
            handler,
            LoadingScreen.LoadingScreenType.White,
            LoadingLook.White,
            3f,
            ShortHoldShots,
            "vr-05b-white",
            moteSprite,
            fails,
            notes
        );
        yield return LoadingKind(
            space,
            handler,
            LoadingScreen.LoadingScreenType.WhiteInstant,
            LoadingLook.White,
            3f,
            ShortHoldShots,
            "vr-05b-white-instant",
            moteSprite,
            fails,
            notes
        );
        yield return LoadingKind(
            space,
            handler,
            LoadingScreen.LoadingScreenType.Plane,
            LoadingLook.Plane,
            7f,
            PlaneHoldShots,
            "vr-05b-plane",
            moteSprite,
            fails,
            notes
        );
        Conclude(fails, notes);
    }

    /// <summary>Least the largest question mark may cover from the eye: the plane it stands for covers 9.8 degrees.
    /// Left at the game's size it drew 2 degrees, cream on a cream cloud.</summary>
    const float MinMarkDegrees = 4f;

    /// <summary>A frame longer than this is a stall. The hitches of a load running in the background stay under it.</summary>
    const float FlightStallMs = 250f;

    bool flightSeen;
    float flightLongestMs;
    float flightLongestClip;
    float flightFill;
    float flightStallClip = -1f;
    float flightStallMs;
    float marksSeconds;
    float marksDegrees;
    float flightRoomSeconds = -1f;
    float flightLoadClip = -1f;
    int flightHolds;
    bool flightHeldAfter;

    /// <summary>The next load's flight as the player sees it, every frame until the room is gone, for vr.05: the
    /// longest frame while the plane flies, how far it got, how long the question marks showed live (a frame held up
    /// by a stall does not count) and how large, and how long the room outlasted the load.</summary>
    IEnumerator WatchFlight()
    {
        float end = Now + 30f;
        while (!LoadingScreenHandler.loading)
        {
            if (!loadWatching || Now > end)
                yield break;
            yield return null;
        }
        int holds = SceneHold.Count;
        var space = FindAnyObjectByType<LoadingSpace>();
        float over = -1f;
        var part = FlightPart.None;
        float clip = 0f;
        // Not stopped with loadWatching: vr.05 waits for the room to go.
        while (space != null && (LoadingScreenHandler.loading || space.Shown))
        {
            yield return null;
            float ms = Time.unscaledDeltaTime * 1000f;
            // The frame that just ended began where the clip stood before it.
            if (part == FlightPart.In)
            {
                flightSeen = true;
                if (clip is >= PlaneFrom and < PlaneTo && ms > flightLongestMs)
                {
                    flightLongestMs = ms;
                    flightLongestClip = clip;
                }
                if (ms > flightStallMs)
                {
                    flightStallMs = ms;
                    flightStallClip = clip;
                }
            }
            part = space.Shown ? space.Flight(out clip) : FlightPart.None;
            // The level's own load is under way: from here on it may be held (SceneHold).
            if (
                flightLoadClip < 0f
                && part == FlightPart.In
                && PhotonNetwork.LevelLoadingProgress is > 0f and < 1f
            )
                flightLoadClip = clip;
            var sky = space.Planetarium;
            if (part != FlightPart.None && sky.PlaneGraphic != null)
            {
                if (sky.PlaneGraphic.color.a >= 0.5f)
                    flightFill = Mathf.Max(flightFill, sky.FillNow);
                float degrees = sky.MarkDegrees(space.EyePoint);
                if (degrees > 0f && FadeView.Alpha < 0.5f && ms <= FlightStallMs)
                {
                    marksDegrees = Mathf.Max(marksDegrees, degrees);
                    if (degrees >= MinMarkDegrees)
                        marksSeconds += ms / 1000f;
                }
            }
            if (!LoadingScreenHandler.loading && over < 0f)
            {
                over = Now;
                flightHeldAfter = SceneHold.Holding;
            }
        }
        flightHolds = SceneHold.Count - holds;
        if (over >= 0f)
            flightRoomSeconds = Now - over;
    }

    // The plane's flight in the clip: from its pop-in to where it vanishes.
    const float PlaneFrom = 1.4f;
    const float PlaneTo = 4.8f;

    /// <summary>What was wrong with the flight of the last real load, or null.</summary>
    string FlightFault(out string note)
    {
        note = F(
            $"flight: longest frame while the plane flew {flightLongestMs:0} ms at clip {flightLongestClip:0.00}, plane seen to {flightFill:0.00} of the route, longest frame of the clip {flightStallMs:0} ms at {flightStallClip:0.00}, level load started at clip {flightLoadClip:0.00}, held {flightHolds} time(s), question marks {marksSeconds:0.0} s live at {marksDegrees:0.0} deg, room gone {flightRoomSeconds:0.0} s after the load"
        );
        return !flightSeen ? "no flight screen seen"
            : flightLongestMs > FlightStallMs ? "the plane stood still in its flight"
            : flightFill < 0.7f ? "the plane was not seen to the end of its flight"
            : marksDegrees < MinMarkDegrees ? "the question marks are too small"
            : marksSeconds < 1f ? "the question marks showed for under 1 s"
            // Alone in the room and loading before the marks stand: the level has to wait for them.
            : flightHolds == 0 && flightLoadClip is >= 0f and < FlightClip.MarksUp - 0.2f
                ? "the level was not held for the flight"
            : flightHeldAfter ? "a scene was still held after the load"
            : flightRoomSeconds < 0f || flightRoomSeconds > FlightClip.RoomLimit + 0.7f
                ? "the flight room outstayed its limit"
            : null;
    }

    IEnumerator LoadingKind(
        LoadingSpace space,
        LoadingScreenHandler handler,
        LoadingScreen.LoadingScreenType type,
        LoadingLook want,
        float hold,
        float[] at,
        string tag,
        bool moteSprite,
        List<string> fails,
        List<string> notes
    )
    {
        // A load already running would make the handler refuse with an error, and a live screen would be adopted
        // instead of the new one.
        yield return WaitFor(
            () => !LoadingScreenHandler.loading && FindAnyObjectByType<LoadingScreen>() == null,
            8f
        );
        if (LoadingScreenHandler.loading)
        {
            fails.Add($"{type}: a load was still running");
            yield break;
        }
        if (FindAnyObjectByType<LoadingScreen>() != null)
            notes.Add($"{type}: an old loading screen was still alive");
        float t0 = Now;
        handler.LoadWithoutDisablingQueue(type, null, HoldFor(hold));
        yield return WaitFor(() => space.Shown, 5f);
        if (!space.Shown)
        {
            fails.Add($"{type}: loading space not shown in 5 s");
        }
        else
        {
            for (int i = 0; i < at.Length; i++)
            {
                yield return WaitFor(() => Now - t0 >= at[i] || !space.Shown, at[i] + 1f);
                // After LateUpdate: the planetarium writes the orbit tilt over the game's Update every frame.
                yield return new WaitForEndOfFrame();
                if (!space.Shown)
                {
                    fails.Add(F($"{type}: loading space gone at {at[i]:0.0} s"));
                    break;
                }
                var shotName = at.Length > 1 ? F($"{tag}-{at[i]:0.#}s") : tag;
                JudgeLook(space, type, want, moteSprite, at[i], fails, notes);
                // Foveation shades the ring and the art coarsely; it must be off while they show (#434).
                notes.Add(F($"foveation level {FoveationDriver.SetLevel:0.00}"));
                if (FoveationDriver.SetLevel > 0f)
                    fails.Add(
                        F($"{type}: foveation level {FoveationDriver.SetLevel:0.00} under it")
                    );
                yield return Shot(shotName);
            }
        }
        yield return WaitFor(() => !LoadingScreenHandler.loading && !space.Shown, 15f);
        if (LoadingScreenHandler.loading || space.Shown)
            fails.Add($"{type}: load or loading space still up 15 s after the hold");
    }

    /// <summary>Least a loading ring may cover from the eye: most of <see cref="LoadingLayout.RingDegrees"/>, which it
    /// misses only by sitting below the eye. The thin ring at 0.12 m drew 2.3 deg, a dot at the horizon.</summary>
    const float MinRingDegrees = LoadingLayout.RingDegrees * 0.8f;
    const float SplashRestSeconds = 5f;

    // The flat splash's middle is its cream clear colour from the burst on; capped at LoadingLooks.VoidCap it reads
    // about 0.78. A void that also takes the edge vignette ring reads 0.36 at 6 s (#421).
    const float MinSplashVoidLuma = 0.6f;

    static void JudgeLook(
        LoadingSpace space,
        LoadingScreen.LoadingScreenType type,
        LoadingLook want,
        bool moteSprite,
        float at,
        List<string> fails,
        List<string> notes
    )
    {
        var c = space.Camera.backgroundColor;
        float luma = LoadingLooks.Luma(new Rgba(c.r, c.g, c.b, c.a));
        var line = new StringBuilder();
        line.Append(
            F(
                $"{type} {at:0.0} s: {space.Look}, clear luma {luma:0.00}, floor {space.FloorShown}, motes {space.MotesShown}"
            )
        );
        if (space.Look != want)
            fails.Add($"{type}: look {space.Look}, expected {want}");
        float ring = space.RingDegrees(space.Camera.transform.position, skip: false);
        line.Append(F($", progress ring {ring:0.0} deg"));
        if (ring < MinRingDegrees)
            fails.Add(
                F($"{type}: progress ring {ring:0.0} deg from the eye, under {MinRingDegrees:0.0}")
            );
        if (want == LoadingLook.White ? luma <= 0.6f : luma >= 0.15f)
            fails.Add(F($"{type}: clear luma {luma:0.00}"));
        if (space.FloorShown != LoadingLooks.HasFloor(want))
            fails.Add($"{type}: floor {(space.FloorShown ? "shown" : "hidden")}");
        if (want == LoadingLook.White)
        {
            // The game's text is cream; on the white void it must carry the void's dark ink.
            var screen = FindAnyObjectByType<LoadingScreen>();
            var text = screen != null ? screen.GetComponentInChildren<TMP_Text>() : null;
            if (text == null)
                fails.Add($"{type}: no loading text");
            else
            {
                var tc = text.color;
                float contrast = LoadingLooks.Contrast(
                    new Rgba(tc.r, tc.g, tc.b),
                    new Rgba(c.r, c.g, c.b)
                );
                line.Append(F($", text contrast {contrast:0.0}:1"));
                if (contrast < LoadingLooks.MinTextContrast)
                    fails.Add(F($"{type}: text contrast {contrast:0.0}:1"));
            }
        }
        if (want == LoadingLook.White && !space.MotesShown)
        {
            if (moteSprite)
                fails.Add($"{type}: no motes in the white void");
            else
                line.Append(" (no UI_BlurCircle on the plane prefab, so no motes)");
        }
        if (want == LoadingLook.Plane)
        {
            var sky = space.Planetarium;
            var pivot = sky?.Pivot;
            float tilt = pivot != null ? Mathf.DeltaAngle(0f, pivot.localEulerAngles.x) : float.NaN;
            line.Append(
                F($", sky {(sky != null ? sky.SkyDistance : 0f):0.0} m, orbit tilt {tilt:0.0}")
            );
            if (sky == null || sky.SkyDistance < 6f)
                fails.Add($"{type}: sky grid not set far off");
            if (pivot == null)
                fails.Add($"{type}: no plane pivot");
            else if (Mathf.Abs(tilt - LoadingPlanetarium.OrbitTilt) > 3f)
                fails.Add(F($"{type}: orbit tilt {tilt:0.0}"));
            if (pivot != null && sky.SkyDistance > 0f)
            {
                // One centre: from the eye the globe as drawn (the Earth, risen to the orbit pivot within the first
                // second) and the sky disc's centre lie on one line.
                var eye = space.EyePoint;
                var globe = sky.Earth != null ? sky.Earth.position : pivot.position;
                float apart = Vector3.Angle(globe - eye, sky.SkyCentre - eye);
                float headOff = Vector3.Distance(eye, space.Camera.transform.position);
                line.Append(
                    F(
                        $", globe {apart:0.0} deg off the sky centre (eye {headOff:0.00} m from the head)"
                    )
                );
                if (at >= 2f && apart > 1f)
                    fails.Add(F($"{type}: globe {apart:0.0} deg off the sky centre"));
            }
            int thirds = sky != null ? sky.LandThirds() : 0;
            float globeDeg = sky != null ? sky.GlobeDegrees(space.EyePoint) : 0f;
            line.Append(
                F(
                    $", added land {sky?.HasExtraLand ?? false}, land thirds {Convert.ToString(thirds, 2)}, globe {globeDeg:0.0} deg wide"
                )
            );
            if (sky != null && !sky.HasExtraLand)
                fails.Add($"{type}: the globe's added land is missing");
            if (thirds != 0b111)
                fails.Add(
                    F($"{type}: land only in thirds {Convert.ToString(thirds, 2)} of the globe")
                );
            // Never smaller than master's planetarium showed it (a6181135, before the globe was centred).
            if (at >= 2f && globeDeg < MasterGlobeDegrees)
                fails.Add(
                    F(
                        $"{type}: globe {globeDeg:0.0} deg wide, under master's {MasterGlobeDegrees:0.0}"
                    )
                );
            var (below, behind, starWidth, starAlpha) = space.StarSpread();
            line.Append(
                F(
                    $", stars {below} below and {behind} behind, least {starWidth:0.0} cm wide at alpha {starAlpha:0.00}"
                )
            );
            if (below < 10 || behind < 10)
                fails.Add(F($"{type}: stars {below} below and {behind} behind the eye"));
            if (starWidth <= 0f || starAlpha < 0.2f)
                fails.Add(F($"{type}: a star {starWidth:0.0} cm wide at alpha {starAlpha:0.00}"));
            // Measured live on the drawn art, after the Earth and the ring have risen.
            var (artUp, artDown, artSide, textDeg) = space.ArtAngles();
            line.Append(
                F(
                    $", art {artUp:0.0} deg up, {artDown:0.0} down, {artSide:0.0} aside, text {textDeg:0.00} deg"
                )
            );
            if (
                at >= 2f
                && (
                    artUp > LoadingLayout.MaxHalfAngleV + 0.5f
                    || artDown > LoadingLayout.MaxHalfAngleV + 0.5f
                    || artSide > LoadingLayout.MaxHalfAngleH + 0.5f
                )
            )
                fails.Add(
                    F($"{type}: art {artUp:0.0} deg up, {artDown:0.0} down, {artSide:0.0} aside")
                );
            // The second fit may leave the grown text a hair under the minimum, never more.
            if (textDeg < ReadableText.MinDegrees * 0.95f)
                fails.Add(F($"{type}: text {textDeg:0.00} deg high"));
            // The plane must show on its arc: the old tilt faded it out over the whole flight.
            var plane = sky != null ? sky.PlaneGraphic : null;
            if (plane == null)
                fails.Add($"{type}: no plane");
            else
            {
                // The orbit fade is ours (canvas renderer); the colour's alpha is the game's Animator, which hides the
                // plane later in the flight and shows the question marks. Judge ours, and the size while it shows.
                float fade = plane.canvasRenderer.GetAlpha();
                float game = plane.color.a;
                float share = sky.PlaneShareNow;
                line.Append(
                    F(
                        $", plane fade {fade:0.00}, game alpha {game:0.00}, {share:0.00} of the globe wide"
                    )
                );
                if (fade < 0.5f)
                    fails.Add(F($"{type}: plane faded to {fade:0.00}"));
                if (game >= 0.5f && share < LoadingLooks.PlaneShare * 0.9f)
                    fails.Add(F($"{type}: plane {share:0.00} of the globe wide"));
                if (at >= PlaneHoldShots[^1])
                {
                    JudgeMarks(space, plane.rectTransform, type, fails, line);
                    JudgeArc(space, type, fails, line);
                }
            }
        }
        notes.Add(line.ToString());
    }

    /// <summary>The question marks stand where the plane vanished: as readable as it, over it and so clear of the cloud
    /// under them, and hardly to the side.</summary>
    static void JudgeMarks(
        LoadingSpace space,
        RectTransform plane,
        LoadingScreen.LoadingScreenType type,
        List<string> fails,
        StringBuilder line
    )
    {
        var mark = space.Planetarium.QuestionMark;
        if (mark == null)
        {
            fails.Add($"{type}: no question marks");
            return;
        }
        float degrees = space.Planetarium.MarkDegrees(space.EyePoint);
        var toMark =
            Quaternion.Inverse(Quaternion.LookRotation(space.Ahead))
            * (mark.position - space.EyePoint);
        var toPlane =
            Quaternion.Inverse(Quaternion.LookRotation(space.Ahead))
            * (plane.position - space.EyePoint);
        float over =
            (Mathf.Atan2(toMark.y, toMark.z) - Mathf.Atan2(toPlane.y, toPlane.z)) * Mathf.Rad2Deg;
        float aside =
            (Mathf.Atan2(toMark.x, toMark.z) - Mathf.Atan2(toPlane.x, toPlane.z)) * Mathf.Rad2Deg;
        line.Append(
            F(
                $", question mark {degrees:0.0} deg, {over:0.0} over the plane's place and {aside:0.0} aside"
            )
        );
        if (degrees < MinMarkDegrees)
            fails.Add(F($"{type}: question mark {degrees:0.0} deg"));
        if (over < 0f || Mathf.Abs(aside) > 5f)
            fails.Add(
                F($"{type}: question mark {over:0.0} deg over the plane's place, {aside:0.0} aside")
            );
    }

    /// <summary>The LOADING arc in every language its font can write: from end to end it stays over the route, as in the
    /// flat game, and its letters are readable. The text is set as LoadingScreenAnimation.cs:27-51 does, with as much of
    /// it as the clip ever shows; the game writes its own again in its next Update.</summary>
    static void JudgeArc(
        LoadingSpace space,
        LoadingScreen.LoadingScreenType type,
        List<string> fails,
        StringBuilder line
    )
    {
        var screen = FindAnyObjectByType<LoadingScreen>();
        var arc = screen != null ? screen.GetComponentInChildren<CircularTextMeshPro>() : null;
        var end = screen != null ? screen.transform.Find("Bar/BarEnd") : null;
        var pivot = space.Planetarium.Pivot;
        if (arc == null || end == null || pivot == null)
        {
            fails.Add($"{type}: no LOADING arc or route");
            return;
        }
        var text = arc.GetComponent<TMP_Text>();
        var toEnd =
            screen.transform.InverseTransformPoint(end.position)
            - screen.transform.InverseTransformPoint(pivot.position);
        float route = Mathf.Abs(Mathf.Atan2(toEnd.x, toEnd.y) * Mathf.Rad2Deg);
        float widest = 0f,
            smallest = float.MaxValue;
        string widestIn = "none",
            smallestIn = "none",
            unread = "";
        var was = LocalizedText.CURRENT_LANGUAGE;
        foreach (LocalizedText.Language language in Enum.GetValues(typeof(LocalizedText.Language)))
        {
            // Swaps the font's Chinese fallback too (LocalizedText.cs:507-517).
            LocalizedText.SetLanguage((int)language);
            var word = LocalizedText.GetText("LOADING");
            if (
                string.IsNullOrEmpty(word)
                || !text.font.HasCharacters(
                    word,
                    out _,
                    searchFallbacks: true,
                    tryAddCharacter: true
                )
            )
            {
                unread += " " + language;
                continue;
            }
            int times =
                language == LocalizedText.Language.SimplifiedChinese ? 4
                : language is LocalizedText.Language.Korean or LocalizedText.Language.Japanese ? 3
                : 5;
            var whole = string.Concat(Enumerable.Repeat(word + "...", times));
            int length = times == 5 ? 50 : whole.Length;
            text.text = whole.Substring(
                0,
                Mathf.Min(whole.Length, Mathf.RoundToInt(length * space.Planetarium.FillNow))
            );
            text.ForceMeshUpdate();
            float side = 0f;
            var info = text.textInfo;
            for (int i = 0; i < info.characterCount; i++)
            {
                var letter = info.characterInfo[i];
                if (!letter.isVisible)
                    continue;
                var vertices = info.meshInfo[letter.materialReferenceIndex].vertices;
                for (int k = 0; k < 4; k++)
                {
                    var v = vertices[letter.vertexIndex + k];
                    side = Mathf.Max(side, Mathf.Abs(Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg));
                }
            }
            if (side > widest)
                (widest, widestIn) = (side, language.ToString());
            float size = space.ArtAngles().Text;
            if (size < smallest)
                (smallest, smallestIn) = (size, language.ToString());
        }
        LocalizedText.SetLanguage((int)was);
        line.Append(
            F(
                $", LOADING arc to {widest:0.0} deg each side at most ({widestIn}), the route's end {route:0.0}; its letters {smallest:0.00} deg at least ({smallestIn}); not in its font:{(unread.Length > 0 ? unread : " none")}"
            )
        );
        // Flat, the text ends 2 degrees short of the route's end (29.3 against 31.4, measured in a picture).
        if (widest > route)
            fails.Add(F($"{type}: the LOADING arc runs {widest - route:0.0} deg past the route"));
        if (smallest < ReadableText.MinDegrees * 0.95f)
            fails.Add(F($"{type}: LOADING letters {smallest:0.00} deg in {smallestIn}"));
    }

    /// <summary>
    /// vr.05d: the flight screen after a load far shorter than its clip, opened as vr.05b does. Left alone, the room
    /// stays until the clip has faded out, with the scout's input off, nothing else blackening it, and through a recenter. Killed by the game
    /// (<c>LoadingScreenHandler.KillCurrentLoadingScreen</c>, LoadingScreenHandler.cs:46), or followed by another load,
    /// it goes at once.
    /// </summary>
    IEnumerator FlightExitsCheck()
    {
        if (!Setting("UI.Loading", "LoadingSpace", true))
        {
            stepSkip = "UI.Loading.LoadingSpace is off";
            yield break;
        }
        var space = FindAnyObjectByType<LoadingSpace>();
        var handler = RetrievableResourceSingleton<LoadingScreenHandler>.Instance;
        var c = Character.localCharacter;
        if (space == null || handler == null || c == null)
        {
            Fail("no LoadingSpace, LoadingScreenHandler or local character");
            yield break;
        }
        var canDoInput = GameMember.Method(typeof(Character), "CanDoInput", Type.EmptyTypes);
        var fails = new List<string>();
        var notes = new List<string>();

        yield return ShortFlight(space, handler, "alone", fails);
        float over = Now;
        if (canDoInput.Invoke(c, null) is true)
            fails.Add("alone: the scout takes input behind the room");
        // A recenter puts the screen back as the game made it and adopts it again later in the frame. Whoever asks in
        // between must still see the flight, or a level it holds would wake (SceneHold).
        space.Release();
        if (space.Flight(out _) != FlightPart.In)
            fails.Add("alone: the flight is lost while the screen is taken back");
        yield return null;
        VRRig.Instance.Recenter();
        var part = FlightPart.None;
        float clip = 0f;
        bool dimmed = false;
        while (space.Shown && Now - over < 10f)
        {
            part = space.Flight(out clip);
            // The scout under the room recenters behind a blink, which the room shows too.
            if (
                !dimmed
                && Now - over > 1.5f
                && part is (FlightPart.In or FlightPart.Loop)
                && VRFade.Target > 0.01f
            )
            {
                dimmed = true;
                fails.Add(
                    F($"alone: the room dims at clip {part} {clip:0.00}, by {VRFade.Holder}")
                );
            }
            yield return null;
        }
        notes.Add(
            F($"alone: room gone {Now - over:0.0} s after the load, clip {part} {clip:0.00}")
        );
        if (Now - over > FlightClip.RoomLimit + 0.7f)
            fails.Add("alone: the room outstayed its limit");
        if (part != FlightPart.Out || clip < FlightClip.OutBlack)
            fails.Add("alone: the room went before the clip had faded out");

        yield return ShortFlight(space, handler, "killed", fails);
        LoadingScreenHandler.KillCurrentLoadingScreen();
        over = Now;
        yield return WaitFor(() => !space.Shown, 5f);
        notes.Add(F($"killed: room gone in {Now - over:0.0} s"));
        if (Now - over > 1.5f)
            fails.Add("killed: the room stayed without its screen");

        yield return ShortFlight(space, handler, "next load", fails);
        handler.LoadWithoutDisablingQueue(LoadingScreen.LoadingScreenType.Basic, null, HoldFor(1f));
        over = Now;
        yield return WaitFor(() => space.Shown && space.Look == LoadingLook.Simple, 3f);
        notes.Add(F($"next load: look {space.Look} after {Now - over:0.0} s"));
        if (!space.Shown || space.Look != LoadingLook.Simple)
            fails.Add("next load: its screen did not take over the room");
        yield return WaitFor(() => !LoadingScreenHandler.loading && !space.Shown, 15f);
        if (space.Shown)
            fails.Add("next load: room still up 15 s later");
        yield return WaitFor(() => FadeView.Alpha < 0.05f, 3f);
        if (FadeView.Alpha >= 0.05f)
            fails.Add(F($"view still faded {FadeView.Alpha:0.00}, held by {VRFade.Holder}"));
        Conclude(fails, notes);
    }

    /// <summary>A flight screen whose load is over about 4 s into its clip; returns 0.5 s after that, with the room
    /// up.</summary>
    static IEnumerator ShortFlight(
        LoadingSpace space,
        LoadingScreenHandler handler,
        string name,
        List<string> fails
    )
    {
        yield return WaitFor(
            () => !LoadingScreenHandler.loading && FindAnyObjectByType<LoadingScreen>() == null,
            8f
        );
        handler.LoadWithoutDisablingQueue(
            LoadingScreen.LoadingScreenType.Plane,
            null,
            HoldFor(0.5f)
        );
        yield return WaitFor(() => !LoadingScreenHandler.loading, 10f);
        yield return Wait(0.5f);
        if (!space.Shown || space.Flight(out _) != FlightPart.In)
            fails.Add($"{name}: the room did not stay for the flight");
    }

    /// <summary>Whether the white void can have motes: the sprite LoadingSpace takes from the plane prefab.</summary>
    static bool PlaneHasBlurCircle(LoadingScreenHandler handler)
    {
        var prefab = handler.loadingScreenPrefabPlane;
        if (prefab == null)
            return false;
        foreach (var image in prefab.GetComponentsInChildren<Image>(true))
        {
            if (image.sprite != null && image.sprite.name == "UI_BlurCircle")
                return true;
        }
        return false;
    }

    static IEnumerator HoldFor(float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
    }

    /// <summary>
    /// vr.541: a real leave to the title, the way the pause menu's quit does (ItemRoom.Leave, PauseMenuMainPage.cs:206
    /// → NetworkConnector.LeaveRoom :406 → OnLeftRoom :222 → <c>SceneManager.LoadScene</c>). ui.menu's scene-cut
    /// hook must cover the headset in a frame before the Title scene loads (the leaving void, or black with the
    /// setting off), and the view must fade in after it.
    /// </summary>
    IEnumerator LeaveVoidCheck()
    {
        if (!Ready)
        {
            stepSkip = "not in an offline level";
            yield break;
        }
        bool voidOn = Setting("UI.Loading", "LoadingSpace", true);
        int start = Time.frameCount;
        int titleFrame = -1;
        float titleAt = 0f;
        UnityEngine.Events.UnityAction<Scene, LoadSceneMode> loaded = (scene, _) =>
        {
            if (titleFrame < 0 && scene.name == MainMenu.SceneName)
            {
                titleFrame = Time.frameCount;
                titleAt = Now;
            }
        };
        // The void renders for one frame offline: queue its eye shot in that frame, from the hook.
        ShotRequest voidShot = null;
        System.Action onLeaving = () =>
        {
            var (index, step) = ShotStep();
            voidShot ??= Enqueue(index, step, "vr-541-leaving", 0f, noteToStep: false);
        };
        SceneManager.sceneLoaded += loaded;
        LoadingSpace.LeavingShown += onLeaving;
        try
        {
            if (PhotonNetwork.InRoom)
            {
                GameHandler
                    .GetService<ConnectionService>()
                    .StateMachine.SwitchState<DisconnectingState>();
                NetworkConnector.LeaveRoom();
            }
            else
            {
                NetworkingUtilities.EnteringRoom = false;
                SceneManager.LoadScene(MainMenu.SceneName);
            }
            yield return WaitFor(() => titleFrame >= 0, 30f);
        }
        finally
        {
            SceneManager.sceneLoaded -= loaded;
            LoadingSpace.LeavingShown -= onLeaving;
        }
        int cut = UIMenuRuntime.CutFrame;
        var leaving =
            LoadingSpace.LeavingFrame >= start ? $"+{LoadingSpace.LeavingFrame - start}" : "none";
        var note =
            $"cut at frame +{cut - start}, title loaded +{titleFrame - start}, "
            + F($"cut fade {UIMenuRuntime.CutFade:0.00}, ")
            + $"void {UIMenuRuntime.CutVoid} (setting {(voidOn ? "on" : "off")}), leaving void frame {leaving}, "
            + "void shot "
            + (
                voidShot == null ? "not queued"
                : !voidShot.Taken ? "not taken yet"
                : $"{voidShot.View} at frame +{voidShot.Frame - start}"
            );
        if (titleFrame < 0)
        {
            Fail("the title did not load in 30 s; " + note);
            yield break;
        }
        // The offline leave may load in the frame it starts, so the cut can share the start frame.
        if (cut < start || cut >= titleFrame)
        {
            Fail("no scene cut before the title load; " + note);
            yield break;
        }
        if (voidOn ? !UIMenuRuntime.CutVoid : UIMenuRuntime.CutFade < 0.99f)
        {
            Fail((voidOn ? "the leaving void did not come up; " : "not black at the cut; ") + note);
            yield break;
        }
        var space = FindAnyObjectByType<LoadingSpace>();
        yield return WaitFor(
            () => (space == null || !space.Leaving) && FadeView.Alpha < 0.01f,
            Mathf.Max(0f, titleAt + 3f - Now)
        );
        if (space != null && space.Leaving)
            Fail("the leaving void stayed up 3 s after the title loaded; " + note);
        else if (FadeView.Alpha >= 0.01f)
            Fail(F($"the view did not fade in within 3 s (fade {FadeView.Alpha:0.00}); ") + note);
        else
            stepNote = note;
    }
}
