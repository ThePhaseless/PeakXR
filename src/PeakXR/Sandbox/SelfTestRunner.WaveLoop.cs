using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Emotes;
using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.447b-wave-loop-haptics</c> (#440, "the emoting is glitching on me" and "the pad vibrates a lot"): guards that
/// one wave plays its emote once and that a head turn is not a wave. WaveGesture fires once per wave and stays
/// <see cref="WaveGesture.Ongoing"/> until a whole Window passes with no swing, and it reads the hand's own travel in
/// tracking space, so a still hand never waves however the head turns. Arm A waves 10 s on one raise: one play, no
/// TooSoon. Arm B holds an open hand still at chin height while the head yaws 15 degrees either way, standing and then
/// walking (the game cuts an emote 0.7 s after the stick moves, CharacterAnimations.cs:278): no play, no TooSoon. Arm C
/// turns the head with the hands at the hips: any pulse there is a haptic source with nothing asked of the hands. Arm D
/// waves both hands on one raise, the second 0.4 s late: one wave, so one play and no TooSoon. Every arm counts plays,
/// emote starts and their lengths, TooSoon reports and buzzes, CueLog pulses and every pulse sent per priority
/// (<see cref="Haptics.LastSent"/>), and names the senders (<see cref="PulseTrace.Since"/>).
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string WaveLoopId = "vr.447b-wave-loop-haptics";

    /// <summary>GestureEmotes' raise margin (its private WaveMargin): the hand above the eyes less 0.15 m.</summary>
    const float WaveRaiseMargin = -0.15f;

    /// <summary>A sent pulse this long after a CueLog pulse or feel on the same hand belongs to that cue (both on
    /// <c>Time.unscaledTime</c>, the clock of <see cref="Haptics.LastSent"/>).</summary>
    const float CuePulseWindow = 0.5f;

    sealed class WaveArm
    {
        public string Name;
        public int Plays;
        public string LastPlayed;
        public int Starts;
        public readonly List<float> Lengths = new();
        public readonly int[] TooSoonReports = new int[2];
        public readonly int[] TooSoonBuzzes = new int[2];
        public readonly int[] CuePulses = new int[2];
        public readonly int[][] Sends = [new int[4], new int[4]];
        public readonly int[] Unlogged = new int[2];
        public int RaisedFrames;
        public int Frames;
        public string Senders;

        public int SendsOn(bool left)
        {
            int n = 0;
            foreach (int s in Sends[left ? 0 : 1])
                n += s;
            return n;
        }

        public string Line(bool hand) =>
            (
                F(
                    $"{Name}: {Plays} wave plays (last '{LastPlayed}'), {Starts} emote starts lasting {(Lengths.Count == 0 ? "-" : string.Join("/", Lengths.ConvertAll(l => F($"{l:0.00}"))))} s, "
                )
                + F(
                    $"TooSoon on the waving hand {TooSoonBuzzes[hand ? 0 : 1]} felt of {TooSoonReports[hand ? 0 : 1]} reported, "
                )
                + F(
                    $"pulses sent L env/amb/cue/alert {Sends[0][0]}/{Sends[0][1]}/{Sends[0][2]}/{Sends[0][3]} R {Sends[1][0]}/{Sends[1][1]}/{Sends[1][2]}/{Sends[1][3]}, "
                )
                + F(
                    $"CueLog pulses L {CuePulses[0]} R {CuePulses[1]}, sends with no CueLog cue L {Unlogged[0]} R {Unlogged[1]}, "
                )
                + F(
                    $"hand raised {RaisedFrames} of {Frames} frames; senders {(string.IsNullOrEmpty(Senders) ? "none" : Senders)}"
                )
            );
    }

    IEnumerator WaveLoopHapticsStep()
    {
        if (!EmotesFeature.Gestures.Value)
        {
            stepSkip = "Emotes.GestureEmotes off";
            yield break;
        }
        yield return Wait(0.2f);
        if (GestureEmotes.WaveAnim == null)
        {
            SetupSkip("no wave emote in EmoteWheel.data");
            yield break;
        }
        var c = Character.localCharacter;
        var emoting = GameMember.Field<CharacterAnimations, bool>("emoting");
        bool hand = !VRInput.LeftHanded;
        HeadFrame(out var head, out var forward, out var right);
        var side = hand ? -right : right;
        var baseTurn = VRInput.HeadRotation;
        var arms = new List<WaveArm>();
        try
        {
            Script(hand).Grip = 0f;
            Script(hand).TriggerTouch = false;
            // Past the 2 s emote cooldown an earlier step may have started, and past the wave vr.447 left going on
            // the other hand (WaveGesture.Window, 1.6 s), which would make arm A's wave a joining hand that plays nothing.
            yield return Wait(2.5f);

            // Arm A: one raise, waving 10 s.
            var waveAt = head + side * 0.25f + forward * 0.2f - Vector3.up * 0.05f;
            yield return MoveTrack(hand, waveAt, 0.3f);
            var a = new WaveArm { Name = "A wave 10 s" };
            yield return WaveArmRun(
                a,
                hand,
                c,
                emoting,
                10f,
                t =>
                    Script(hand).Position =
                        waveAt + right * (0.12f * Mathf.Sin(2f * Mathf.PI * 1.5f * t))
            );
            arms.Add(a);
            yield return Rest(hand, head, forward, side);

            // Arm B: an open hand still at the chin, 0.3 m ahead, the head yawing 15 degrees at 1 Hz; then walking.
            var chin = head + forward * 0.3f - Vector3.up * 0.12f;
            yield return MoveTrack(hand, chin, 0.3f);
            void Yaw(float t) =>
                ScriptHead(
                    head,
                    Quaternion.AngleAxis(15f * Mathf.Sin(2f * Mathf.PI * t), Vector3.up) * baseTurn
                );
            var b = new WaveArm { Name = "B head yaw, hand still" };
            yield return WaveArmRun(b, hand, c, emoting, 6f, Yaw);
            arms.Add(b);
            ScriptHead(head, baseTurn);
            yield return Rest(hand, head, forward, side);
            yield return MoveTrack(hand, chin, 0.3f);
            var bw = new WaveArm { Name = "B head yaw, hand still, walking" };
            Script(true).Stick = new Vector2(0f, 0.6f);
            yield return WaveArmRun(bw, hand, c, emoting, 6f, Yaw);
            Script(true).Stick = Vector2.zero;
            arms.Add(bw);
            ScriptHead(head, baseTurn);
            yield return Rest(hand, head, forward, side);

            // Arm C: hands at the hips, the head yawing as in B.
            var hips = head - Vector3.up * 0.75f;
            yield return MoveTrack(true, hips - right * 0.2f, 0.3f);
            yield return MoveTrack(false, hips + right * 0.2f, 0.3f);
            var cArm = new WaveArm { Name = "C head yaw, hands at the hips" };
            yield return WaveArmRun(cArm, hand, c, emoting, 6f, Yaw);
            arms.Add(cArm);
            ScriptHead(head, baseTurn);

            // Arm D: both hands wave on one raise, the second starting 0.4 s late: one wave, so one play and no TooSoon.
            var otherAt = head - side * 0.25f + forward * 0.2f - Vector3.up * 0.05f;
            Script(!hand).Grip = 0f;
            Script(!hand).TriggerTouch = false;
            yield return MoveTrack(hand, waveAt, 0.3f);
            yield return MoveTrack(!hand, otherAt, 0.3f);
            var d = new WaveArm { Name = "D both hands wave" };
            yield return WaveArmRun(
                d,
                hand,
                c,
                emoting,
                4f,
                t =>
                {
                    Script(hand).Position =
                        waveAt + right * (0.12f * Mathf.Sin(2f * Mathf.PI * 1.5f * t));
                    Script(!hand).Position =
                        otherAt
                        + right
                            * (0.12f * Mathf.Sin(2f * Mathf.PI * 1.5f * Mathf.Max(0f, t - 0.4f)));
                }
            );
            arms.Add(d);
            yield return MoveTrack(true, hips - right * 0.2f, 0.3f);
            yield return MoveTrack(false, hips + right * 0.2f, 0.3f);
        }
        finally
        {
            Script(true).Stick = Vector2.zero;
            ReleaseHead();
        }
        // Leave the next step (vr.446) as before: no emote playing and the cooldown past.
        yield return WaitFor(() => !emoting(c.refs.animations), 3f);
        yield return Wait(2.2f);

        var fails = new List<string>();
        var notes = new List<string>();
        foreach (var arm in arms)
        {
            Plugin.Log.LogInfo($"[selftest] {WaveLoopId}: {arm.Line(hand)}");
            notes.Add(arm.Line(hand));
        }
        if (arms.Count < 5)
        {
            Conclude(fails, notes);
            yield break;
        }
        var (armA, armB, armBw, armC, armD) = (arms[0], arms[1], arms[2], arms[3], arms[4]);
        int i = hand ? 0 : 1;
        if (armA.Plays != 1 || armA.TooSoonBuzzes[i] > 0)
            fails.Add(
                $"arm A: one raise waved 10 s gave {armA.Plays} wave plays and {armA.TooSoonBuzzes[i]} TooSoon buzzes (want 1 play, no buzz): one wave plays its emote once (WaveGesture, #440); 0 plays means a dead detector, a cooldown still running or another hand's wave still going"
            );
        foreach (var arm in new[] { armB, armBw })
            if (arm.Plays > 0 || arm.TooSoonBuzzes[i] > 0)
                fails.Add(
                    $"arm {arm.Name}: a still hand under a 15 deg head yaw gave {arm.Plays} wave plays, {arm.Starts} emote starts and {arm.TooSoonBuzzes[i]} TooSoon buzzes (want none): the wave must read the hand's own travel, not the head's turn (#440)"
                );
        if (armC.SendsOn(true) + armC.SendsOn(false) > 0)
            fails.Add(
                $"arm C: with the hands at the hips and only the head turning, {armC.SendsOn(true)} pulses went to the left hand and {armC.SendsOn(false)} to the right ({armC.Unlogged[0] + armC.Unlogged[1]} with no CueLog cue), from {armC.Senders}: a haptic source nothing in the hands asked for (#440)"
            );
        if (armD.Plays != 1 || armD.TooSoonBuzzes[0] + armD.TooSoonBuzzes[1] > 0)
            fails.Add(
                $"arm D: both hands waving on one raise gave {armD.Plays} wave plays and TooSoon buzzes L {armD.TooSoonBuzzes[0]} R {armD.TooSoonBuzzes[1]} (want 1 play, no buzz): a second hand joining is the same wave (#440)"
            );
        if (armB.RaisedFrames < armB.Frames / 2)
            notes.Add(
                "arm B: the hand read raised in under half the frames, so a clean B proves less than it says"
            );
        Conclude(fails, notes);
    }

    /// <summary>Runs one arm for <paramref name="seconds"/>, calling <paramref name="move"/> with the arm's time each
    /// frame, and fills <paramref name="arm"/>'s counts.</summary>
    static IEnumerator WaveArmRun(
        WaveArm arm,
        bool hand,
        Character c,
        HarmonyLib.AccessTools.FieldRef<CharacterAnimations, bool> emoting,
        float seconds,
        System.Action<float> move
    )
    {
        var cue = CueLog.Capture;
        int plays = GestureEmotes.PlayCount;
        int felt = Affordance.Count;
        int traceMark = PulseTrace.Mark;
        float start = Now;
        var reasonAt = new float[2];
        var pulseAt = new float[2];
        var feelAt = new float[2][];
        var lastCue = new float[2] { float.NegativeInfinity, float.NegativeInfinity };
        var sentAt = new float[2][];
        for (int h = 0; h < 2; h++)
        {
            ref var ch = ref cue.Hand(h == 0);
            reasonAt[h] = ch.ReasonAt;
            pulseAt[h] = ch.PulseAt;
            feelAt[h] = (float[])ch.FeelAt.Clone();
            sentAt[h] = new float[4];
            for (int p = 0; p < 4; p++)
                sentAt[h][p] = Haptics.LastSent(h == 0, (HapticPriority)p);
        }
        bool wasEmoting = emoting(c.refs.animations);
        float emoteFrom = Now;
        for (float t = 0f; t < seconds; t = Now - start)
        {
            move(t);
            yield return null;
            arm.Frames++;
            // Tracking space is in real metres, as the gesture's thresholds (RealScale.Real).
            if (VRInput.Hand(hand).Position.y > VRInput.HeadPosition.y + WaveRaiseMargin)
                arm.RaisedFrames++;
            bool now = emoting(c.refs.animations);
            if (now && !wasEmoting)
            {
                arm.Starts++;
                emoteFrom = Now;
            }
            else if (!now && wasEmoting)
                arm.Lengths.Add(Now - emoteFrom);
            wasEmoting = now;
            if (Affordance.Count != felt)
            {
                if (Affordance.LastReason == DenyReason.TooSoon)
                    arm.TooSoonBuzzes[Affordance.LastLeft ? 0 : 1]++;
                felt = Affordance.Count;
            }
            for (int h = 0; h < 2; h++)
            {
                ref var ch = ref cue.Hand(h == 0);
                if (ch.ReasonAt != reasonAt[h])
                {
                    reasonAt[h] = ch.ReasonAt;
                    if (ch.Reason == DenyReason.TooSoon)
                        arm.TooSoonReports[h]++;
                }
                bool logged = ch.PulseAt != pulseAt[h];
                pulseAt[h] = ch.PulseAt;
                for (int f = 0; f < CueHand.FeelCount; f++)
                    if (ch.FeelAt[f] != feelAt[h][f])
                    {
                        feelAt[h][f] = ch.FeelAt[f];
                        logged = true;
                    }
                if (logged)
                {
                    arm.CuePulses[h]++;
                    lastCue[h] = Time.unscaledTime;
                }
                for (int p = 0; p < 4; p++)
                {
                    float sent = Haptics.LastSent(h == 0, (HapticPriority)p);
                    if (sent == sentAt[h][p])
                        continue;
                    sentAt[h][p] = sent;
                    arm.Sends[h][p]++;
                    if (sent - lastCue[h] > CuePulseWindow)
                        arm.Unlogged[h]++;
                }
            }
        }
        if (wasEmoting)
            arm.Lengths.Add(Now - emoteFrom);
        arm.Plays = GestureEmotes.PlayCount - plays;
        arm.LastPlayed = GestureEmotes.LastPlayed;
        arm.Senders = PulseTrace.Since(traceMark, start, 12);
    }

    /// <summary>The waving hand lowered beside the hips, open, until the 2 s emote cooldown has passed.</summary>
    IEnumerator Rest(bool hand, Vector3 head, Vector3 forward, Vector3 side)
    {
        yield return MoveTrack(hand, head - Vector3.up * 0.7f + side * 0.2f + forward * 0.1f, 0.3f);
        yield return Wait(2.5f);
    }
}
