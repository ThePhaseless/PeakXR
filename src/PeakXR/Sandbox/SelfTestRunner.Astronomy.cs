using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Interact.Binoculars;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>vr.656 (#401 F27): in VR the Astronomy badge follows the binocular lens, not the head.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The loop's Alpine segment sat on another biome: vr.656 waits for a Mesa level
    /// (<see cref="TornadoTrip"/> or <see cref="AstronomyTrip"/>).</summary>
    bool astronomyPending;

    /// <summary>The Mesa level and segment vr.656 loads when today's map has no Mesa biome (Needs).</summary>
    static readonly string[] MesaTripIds = { "08-mesa-level", "08-mesa-Alpine" };

    /// <summary>Hours tried, in order, for a sun bright enough for the badge and clear of the body.</summary>
    static readonly float[] AstronomyHours = { 10f, 14f, 9f, 15f, 12f };

    /// <summary>The game's badge cone round the sun (Action_ShowBinocularOverlay.cs:47), degrees.</summary>
    const float SunCone = 10f;

    /// <summary>How far from the body's centre toward the sun leg 2 holds the hand, m: on the sight line.</summary>
    const float AstronomyOnLine = 0.7f;

    /// <summary>The game's least sun intensity for the badge (Action_ShowBinocularOverlay.cs:42).</summary>
    const float SunBright = 5f;

    /// <summary>The hour vr.656 holds the clock at, or below 0 before it chose one.</summary>
    float astronomyHour = -1f;

    /// <summary>Run in the segment loop at the Alpine segment, where a Mesa map puts its Mesa (MapHandler.cs:1147).
    /// On another biome the step waits for a Mesa level at the end of the run.</summary>
    IEnumerator AstronomySteps()
    {
        var map = Singleton<MapHandler>.Instance;
        // A flat run lists the VR step as not run (VRStepRuns) with no level load.
        if (VRRun && map != null && map.GetCurrentBiome() != Biome.BiomeType.Mesa)
        {
            astronomyPending = true;
            Plugin.Log.LogInfo(
                $"[selftest] astronomy step: this map's Alpine segment is {map.GetCurrentBiome()}; it runs on a Mesa level at the end"
            );
            yield break;
        }
        yield return AstronomyStep();
    }

    /// <summary>vr.656 here when it waits for a Mesa and this segment is one (the tornado trip's Alpine jump).</summary>
    IEnumerator AstronomyIfMesa()
    {
        var map = Singleton<MapHandler>.Instance;
        if (!astronomyPending || map == null || map.GetCurrentBiome() != Biome.BiomeType.Mesa)
            yield break;
        astronomyPending = false;
        yield return AstronomyStep();
    }

    /// <summary>vr.656, then the clock back where it was (the shots after it are named for their hour) and Hold mode
    /// off: a timed-out step skips its own lowering.</summary>
    IEnumerator AstronomyStep()
    {
        var days = DayNightManager.instance;
        float hour = days != null ? days.timeOfDay : -1f;
        yield return ItemStep("vr.656-astronomy-lens", "Binoculars", 60f, AstronomyLensStep);
        astronomyHour = -1f;
        BinocularsConfig.ForceHold = false;
        if (hour >= 0f && DayNightManager.instance != null)
            DayNightManager.instance.setTimeOfDay(hour);
    }

    /// <summary>
    /// vr.656 when no segment so far stood on the Mesa: a level whose biome ids have 'M' is loaded as the snow trip
    /// loads an Alpine one (<see cref="SnowTrip"/>), then its Alpine segment, where the Mesa sits. With no such level,
    /// or a load that failed, the step still runs and skips with the biome.
    /// </summary>
    IEnumerator AstronomyTrip()
    {
        if (!astronomyPending)
            yield break;
        astronomyPending = false;
        // A filtered run that does not name the step loads nothing.
        if (Filtered("08-mesa-level"))
            yield break;
        var map = Singleton<MapHandler>.Instance;
        if (map == null || map.GetCurrentBiome() != Biome.BiomeType.Mesa)
        {
            int level = LevelWithBiome('M', out string where);
            if (level >= 0)
            {
                where = "Mesa " + where;
                int offset = NextLevelService.debugLevelIndexOffset;
                yield return Run("08-mesa-level", 480f, BiomeLevel(level, "08-mesa-level", where));
                NextLevelService.debugLevelIndexOffset = offset;
                map = Singleton<MapHandler>.Instance;
                if (Ready && map != null)
                {
                    settleHome.Clear();
                    if (VRSession.Active && VRRig.Instance != null && VRRig.Instance.Head != null)
                        levelFacing = Flat(VRRig.Instance.Head.forward);
                    SandboxActions.SetGodMode(true);
                    if (map.GetCurrentSegment() != Segment.Alpine)
                        yield return Run(
                            "08-mesa-" + Segment.Alpine,
                            120f,
                            Jump(Segment.Alpine, "08-mesa-" + Segment.Alpine)
                        );
                }
            }
            else
                Plugin.Log.LogInfo(
                    "[selftest] astronomy step: no other level has the Mesa biome (MapBaker.BiomeIDs)"
                );
        }
        yield return AstronomyStep();
    }

    /// <summary>The way to the sun now, with the clock held at <see cref="astronomyHour"/> (the day turns the sun
    /// 0.6 degrees a second, DayNightManager.cs:51).</summary>
    Vector3 SunWay()
    {
        var days = DayNightManager.instance;
        if (astronomyHour >= 0f)
            days.setTimeOfDay(astronomyHour);
        return -days.sun.transform.forward;
    }

    /// <summary>The lens's sight line from the sun to the body (Action_ShowBinocularOverlay.cs:49-50, as
    /// BinocularLens.LookAtSun runs it): nothing in the way but the body itself and the <paramref name="held"/>
    /// binoculars.</summary>
    static bool SunClear(Character c, Vector3 toSun, Item held = null)
    {
        var hit = SunHit(c, toSun);
        return hit == null
            || hit.root == c.transform.root
            || (held != null && hit.root == held.transform.root);
    }

    /// <summary>The first thing on the game's sight line from the sun to the body, or null.</summary>
    static Transform SunHit(Character c, Vector3 toSun) =>
        HelperFunctions
            .LineCheck(c.Center + toSun * 1000f, c.Center, HelperFunctions.LayerType.AllPhysical)
            .transform;

    /// <summary>
    /// vr.656 (#401 F27): on the Mesa in daylight, binoculars raised (Hold mode, the trigger held). The game asks for
    /// the Astronomy badge from <c>TestLookAtSun</c> (Action_ShowBinocularOverlay.cs:40-55) along <c>MainCamera</c>'s
    /// forward, the headset in VR; PeakXR skips that in VR (<see cref="BinocularsPatches.SunLook"/>) and asks along
    /// the lens (<see cref="BinocularLens"/>). Leg 1: the head looks at the sun, the lens 30 degrees below the horizon:
    /// no ask. Leg 2: the lens on the sun, the head 30 degrees down: asks. Asks are counted by the progress guard,
    /// which blocks them (<see cref="SelfTestProgressGuard.AstronomyAsks"/>), so the badge is never granted.
    /// </summary>
    IEnumerator AstronomyLensStep(Item prefab)
    {
        var c = Character.localCharacter;
        var map = Singleton<MapHandler>.Instance;
        var days = DayNightManager.instance;
        Biome.BiomeType? biome = map != null ? map.GetCurrentBiome() : null;
        if (biome != Biome.BiomeType.Mesa)
        {
            SetupSkip($"biome is {biome?.ToString() ?? "unknown"}: needs a Mesa-biome map");
            yield break;
        }
        // Without the guard the lens would grant the player's real badge.
        if (!SelfTestProgressGuard.Active)
        {
            SetupSkip("the progress guard is off, so an ask would grant the real badge");
            yield break;
        }
        if (days == null || days.sun == null || c == null)
        {
            SetupSkip("no DayNightManager sun or no character");
            yield break;
        }
        astronomyHour = -1f;
        var tried = new List<string>();
        foreach (float hour in AstronomyHours)
        {
            days.setTimeOfDay(hour);
            yield return Wait(0.5f);
            var way = -days.sun.transform.forward;
            float up = 90f - Vector3.Angle(way, Vector3.up);
            bool clear = SunClear(c, way);
            tried.Add(
                F($"{hour:0} h: intensity {days.sun.intensity:0.0}, {up:0} deg up, clear {clear}")
            );
            if (days.sun.intensity >= SunBright && clear && up >= 20f && up <= 70f)
            {
                astronomyHour = hour;
                break;
            }
        }
        if (astronomyHour < 0f)
        {
            SetupSkip("no hour with the badge's sun: " + string.Join("; ", tried));
            yield break;
        }
        var rig = VRRig.Instance;
        // Facing the sun's way, so both legs are a nod and a wrist turn.
        Face(rig.Head.position + Flat(SunWay()));
        yield return Wait(0.3f);
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        var binoculars = item.GetComponentInChildren<Action_ShowBinocularOverlay>();
        // The airport's prop binoculars never test the sun (Action_ShowBinocularOverlay.cs:17, isProp).
        if (binoculars == null || binoculars.isProp)
        {
            Fail(
                "could not set up: "
                    + item.name
                    + " has no Action_ShowBinocularOverlay, or is the prop"
            );
            yield break;
        }
        yield return GripForUse(left);
        HeadFrame(out var head, out var forward, out var right);
        // Out to the side at the chest: off the sight line from the sun to the body's centre.
        SetHand(left, head + forward * 0.3f + (left ? -right : right) * 0.3f + Vector3.down * 0.3f);
        BinocularsConfig.ForceHold = true;
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        // The lens camera is built in the lens's first LateUpdate (BinocularLens.EnsureResources), after the frame the
        // toggle raised them: wait for it too.
        yield return WaitFor(
            () => binoculars.binocularsActive && BinocularLens.LensForward != null,
            GameTiming.Budget(GameTiming.UseSeconds(item), 1f)
        );
        if (!binoculars.binocularsActive || BinocularLens.LensForward == null)
        {
            AstronomyLower(left);
            Fail("binoculars did not raise with the trigger held (Hold mode), or no lens runs");
            yield break;
        }

        // Leg 1: the head on the sun, the lens 30 degrees below the horizon on the sun's side.
        Vector3 Below() => (Flat(SunWay()) - Vector3.up * 0.58f).normalized;
        // The hand low at its side, under the body's centre: the sight line rises from there, so the binoculars are off
        // it and the game's own look (which they would block as well) is what is tested.
        var side = Flat(rig.Head.right) * (left ? -1f : 1f);
        yield return MoveTo(
            left,
            () => c.Center + side * 0.3f + Flat(SunWay()) * 0.2f + Vector3.down * 0.25f,
            0.4f
        );
        var one = new AstronomyLeg();
        yield return AstronomyWatch(left, () => SunWay(), Below, one);
        // Leg 2: the lens on the sun, the head 30 degrees down, and the hand up on the sight line from the sun to the
        // body, so the held binoculars sit on it: the lens must look past them (#401).
        yield return MoveTo(left, () => c.Center + SunWay() * AstronomyOnLine, 0.4f);
        var two = new AstronomyLeg();
        yield return AstronomyWatch(left, Below, () => SunWay(), two);
        float heldHour = astronomyHour;
        AstronomyLower(left);
        yield return Wait(0.3f);

        var note = F(
            $"{heldHour:0} h, sun {days.sun.intensity:0.0}; head on the sun: {one.Note()}; lens on the sun: {two.Note()}"
        );
        if (!one.Clear || !two.Clear)
            SetupSkip("the sight line from the sun to the body was blocked during a leg: " + note);
        else if (one.HeadMax > SunCone * 0.5f || one.LensMin < 20f)
            SetupSkip("leg 1 never had the head on the sun and the lens off it: " + note);
        else if (one.OnLine > 0)
            SetupSkip(
                "leg 1 had the binoculars on the sight line, which blocks the game's own look too: "
                    + note
            );
        else if (two.LensMax > SunCone - 2f || two.HeadMin < 20f)
            SetupSkip("leg 2 never had the lens on the sun and the head off it: " + note);
        else if (two.OnLine == 0)
            SetupSkip("leg 2 never had the binoculars on the sight line: " + note);
        else if (one.Asks > 0)
            Fail(
                "the head's look asked for the Astronomy badge with the lens off the sun: " + note
            );
        else if (two.Asks == 0)
            Fail("the lens on the sun asked for no Astronomy badge: " + note);
        else
            Note(note);
    }

    void AstronomyLower(bool left)
    {
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        BinocularsConfig.ForceHold = false;
        EndGlance();
        astronomyHour = -1f;
    }

    /// <summary>What one vr.656 leg saw: the angles of the head (<c>MainCamera</c>'s forward, as the game reads it) and
    /// the lens off the sun, the sight line and the asks blocked meanwhile.</summary>
    sealed class AstronomyLeg
    {
        public float HeadMin = float.PositiveInfinity;
        public float HeadMax;
        public float LensMin = float.PositiveInfinity;
        public float LensMax;
        public bool Clear = true;
        public int Asks;

        /// <summary>Frames the held binoculars themselves were the first thing on the sight line.</summary>
        public int OnLine;

        public string Note() =>
            FormattableString.Invariant(
                $"head {HeadMin:0.0}-{HeadMax:0.0} deg off it, lens {LensMin:0.0}-{LensMax:0.0} deg, sight line clear {Clear}, the binoculars on it {OnLine} frame(s), {Asks} badge ask(s)"
            );
    }

    /// <summary>One vr.656 leg: the head turns to <paramref name="head"/> and the lens to <paramref name="lens"/>,
    /// then 1.5 s are watched.</summary>
    IEnumerator AstronomyWatch(bool left, Func<Vector3> head, Func<Vector3> lens, AstronomyLeg leg)
    {
        var rig = VRRig.Instance;
        LookAtPoint(rig.Head.position + head() * 50f, exact: true);
        // The held item follows the hand with a lag: turn the hand by what the lens still misses, a few times.
        for (int i = 0; i < 16; i++)
        {
            LookAtPoint(rig.Head.position + head() * 50f, exact: true);
            if (BinocularLens.LensForward is not { } now)
                break;
            var want = lens();
            if (Vector3.Angle(now, want) <= 2f)
                break;
            var o = rig.Origin.rotation;
            var turn = Quaternion.Inverse(o) * Quaternion.FromToRotation(now, want) * o;
            HoldTurn(left, turn * Script(left).Rotation);
            yield return Wait(0.2f);
        }
        yield return Wait(0.5f);
        var c = Character.localCharacter;
        int before = SelfTestProgressGuard.AstronomyAsks;
        var held = HeldItem();
        for (float end = Now + 1.5f; Now < end; )
        {
            var sun = SunWay();
            LookAtPoint(rig.Head.position + head() * 50f, exact: true);
            var cam = MainCamera.instance;
            float h = cam != null ? Vector3.Angle(cam.transform.forward, sun) : 180f;
            float l = BinocularLens.LensForward is { } f
                ? Vector3.Angle(f, sun)
                : float.PositiveInfinity;
            leg.HeadMin = Mathf.Min(leg.HeadMin, h);
            leg.HeadMax = Mathf.Max(leg.HeadMax, h);
            leg.LensMin = Mathf.Min(leg.LensMin, l);
            leg.LensMax = Mathf.Max(leg.LensMax, l);
            leg.Clear &= SunClear(c, sun, held);
            if (held != null && SunHit(c, sun) is { } on && on.root == held.transform.root)
                leg.OnLine++;
            yield return null;
        }
        leg.Asks = SelfTestProgressGuard.AstronomyAsks - before;
    }
}
