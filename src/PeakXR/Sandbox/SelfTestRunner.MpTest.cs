using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Diagnostics;
using PeakXR.Framework;
using PeakXR.Locomotion;
using PeakXR.Net;
using PeakXR.Rig;
using PeakXR.Social;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using Photon.Pun;
using Steamworks;
using UnityEngine;
using Zorro.Core;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// The <c>-peakxr-mptest</c> script (client A of the two-client test, docs/testing.md). It joins the lobby a vanilla
/// peer hosts (or hosts one for that peer under <c>-mprole a-host</c>, <see cref="MpHost"/>), then plays a VR sequence with the scripted hands: walk, emote, ping, board, open a suitcase, grab,
/// drop, pick up, throw, eat, holster and draw, climb, two-hand hold, feed the host, then the social steps (a refused
/// feed and reach, help-up, kick, carry, the host's pack, an item stashed into it, pal jump, a far campfire, spectating). Every step ends with
/// a line in <c>a-checkpoints.jsonl</c>, which the observer answers with its own snapshot under the same name. A
/// spawns nothing itself and uses no sandbox, and every action is one the controllers can make, with two exceptions that use
/// the game's own commands on a character the issuer owns: the host is asked (<see cref="MpRequest"/>) to pass out,
/// get webbed, wake, step onto A or onto open ground, wear a pack or spawn an item at A's feet, and A passes itself out (Character.PassOut)
/// to spectate and wakes after.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const float MpMinutes = 30f;

    /// <summary>Hold still after each checkpoint so the observer's snapshot (polled every 0.25 s) sees the same state.</summary>
    const float CheckpointHold = 2f;

    const float NearItems = 40f;

    /// <summary>How far (m) A walks to a closed suitcase.</summary>
    const float LuggageFar = 80f;

    /// <summary>How far (m) from the head a scripted hand may reach toward a friend: about a real arm.</summary>
    const float MpArmReach = 0.85f;

    /// <summary>How far (m) from the eye the feed steps hold an item out: a bent arm the avatar's ragdoll arm keeps up
    /// with. At the full 0.85 m the arm fell 0.25-0.67 m behind the controller, the hand weld let go and rejoined over
    /// and over, and the item jumped about the mouth so it never rested (MP runs 31 and 32).</summary>
    const float MpFeedHold = 0.6f;

    /// <summary>Set by <see cref="MpTestFeature"/>; non-null switches this runner to the mp script.</summary>
    internal static string MpDirectory;

    /// <summary>Set by <see cref="MpTestFeature"/> from <c>-mprole a-host</c> (<see cref="MpRole"/>): A hosts and B
    /// joins. False keeps today's roles, B hosting.</summary>
    internal static bool MpAHosts;

    readonly Dictionary<string, string> cpExtra = new(StringComparer.Ordinal);
    string cpPath;
    int cpItemId = -1;
    Item mpItem;

    /// <summary>The steps of a filtered run (<see cref="MpSteps.Chosen"/>); null runs them all.</summary>
    string[] mpChosen;

    static double Unix => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;

    /// <summary>A friend to play with: B in an online room, or the self-test's dummy (<see cref="DummyFriend"/>).</summary>
    static bool MpReady =>
        !LoadingScreenHandler.loading
        && Character.localCharacter != null
        && ((PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode) || DummyFriend.Active);

    void StartMp()
    {
        shotDir = MpDirectory;
        logPath = Path.Combine(MpDirectory, "a-mptest.log");
        cpPath = Path.Combine(MpDirectory, "a-checkpoints.jsonl");
        try
        {
            var marker = Path.Combine(MpDirectory, MpDir.Marker);
            bool clear = MpDir.MayClear(
                MpDirectory,
                MpDir.UnixHome(
                    Environment.GetEnvironmentVariable("HOME"),
                    Environment.GetEnvironmentVariable("WINEHOMEDIR")
                ),
                Directory.Exists(MpDirectory),
                File.Exists(marker)
            );
            Directory.CreateDirectory(MpDirectory);
            if (clear)
            {
                File.WriteAllText(marker, "");
                foreach (var old in Directory.GetFiles(MpDirectory, "a-*"))
                    File.Delete(old);
                // A hosts: the last run's lobby.json is A's own (B ignores one older than its start anyway).
                if (MpAHosts)
                    File.Delete(Path.Combine(MpDirectory, "lobby.json"));
            }
            else
                Plugin.Log.LogWarning(
                    UserPath.Redact(
                        $"[mptest] not deleting old a-* files{(MpAHosts ? " or lobby.json" : "")} in {MpDirectory}: the test did not make that folder; use an empty one"
                    )
                );
            File.WriteAllText(logPath, Header() + "\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.LogError(
                UserPath.Redact($"[mptest] cannot prepare {MpDirectory}: {e.Message}")
            );
        }
        Plugin.Log.LogInfo(UserPath.Redact($"[mptest] started, results in {MpDirectory}"));
        if (SelfTestFeature.OnlySpec is { } spec)
        {
            // A typo would run the way to the beach and nothing else, so it ends here.
            string bad =
                !StepFilter.TryParse(spec, out var wanted, out string error) ? error
                : wanted.MatchingNothing(MpSteps.All, Array.Empty<string>()) is { Length: > 0 } none
                    ? "matches no two-client step: " + string.Join(", ", none)
                : null;
            if (bad != null)
            {
                Plugin.Log.LogError($"[mptest] {SelfTestFeature.OnlyFlag}: {bad}");
                MpFinish($"{SelfTestFeature.OnlyFlag}: {bad}");
                return;
            }
            mpChosen = MpSteps.Chosen(wanted);
            Plugin.Log.LogInfo("[mptest] only: " + string.Join(", ", mpChosen));
        }
        StartCoroutine(
            Guard(
                MpScript(),
                Now + MpMinutes * 60f,
                e =>
                {
                    Plugin.Log.LogError("[mptest] script aborted: " + (e?.ToString() ?? "timeout"));
                    MpFinish(e == null ? "timeout" : "aborted: " + e.Message);
                }
            )
        );
    }

    IEnumerator MpScript()
    {
        // This run pins no settings and scripts the triggers: no start height prompt.
        Rig.RigDriver.NoStartHeight = true;
        yield return Run("mp.title", 180f, Title());
        if (VRRun)
            yield return Run("vr.00-session", 60f, Session());
        // Scripted hands for the whole run; nobody holds the controllers.
        if (VRSession.Active)
            BeginHands();

        // Under a-host the step hosts instead; it keeps the join's name and fields, which mp-check reads.
        if (MpAHosts)
            yield return MpStep("join", 420f, false, MpHost());
        else
            yield return MpStep("join", 300f, false, MpJoin());
        if (!MpReady || Host() == null)
        {
            MpFinish("not in the host's room");
            yield break;
        }
        // Before the first peer step (#346), and again below: the island brings a new character.
        yield return MpStep("eyes-airport", 40f, true, MpEyesLearned());
        yield return MpStep("walk-to-host", 60f, true, WalkTo(HostCenter, 1.5f, true));
        yield return MpStep("emote", 20f, true, EmoteStep());
        // A host-owned scene button refused for this non-host (WP5 body, SelfTestRunner.World.cs); SKIP when none.
        // Under a-host A owns every scene button, so nothing refuses it: SKIP with that reason.
        yield return MpStep(
            "scene-button",
            60f,
            true,
            MpAHosts
                ? MpSkip("A hosts: every scene button is A's own, so none refuses it")
                : MpSceneButton()
        );
        yield return MpStep("board", 400f, false, Board());
        if (!MpReady || Singleton<MapHandler>.Instance == null)
        {
            MpFinish("no level after boarding");
            yield break;
        }
        yield return MpStep("eyes-beach", 40f, true, MpEyesLearned());
        yield return MpStep("regroup", 60f, true, WalkTo(HostCenter, 1.5f, true));
        // On the beach, not the airport: the corridor B spawns in has a wall a metre off, so there A's body filled B's
        // picture of the ping and no ground lay 3 m out for B's own (#130).
        yield return MpStep("ping", 15f, true, PingStep());
        yield return MpStep("ping-seen", 20f, true, PingSeen());
        yield return MpStep("vr.632-peer-gaze", 30f, true, MpPeerGaze());
        yield return MpStep("vr.306-glance-peer", 40f, true, MpGlancePeer());
        yield return MpStep("vr.316-peer-stance", 300f, true, MpPeerStance());
        yield return MpStep("vr.314-idle-eyes", 120f, true, MpIdleEyes());
        yield return MpStep("vr.363-peer-arm-edge", 60f, true, MpPeerArmEdge());
        yield return MpStep("luggage", 300f, true, OpenLuggage());
        yield return MpStep("grab", 60f, true, GrabNearest(food: false));
        // One item passes along this chain (mpItem): a link after a failed one would judge what that failure left.
        yield return MpStep("drop", 15f, true, DropByButton(), after: "grab");
        yield return MpStep("pickup", 60f, true, PickUpAgain(), after: "drop");
        yield return MpStep("throw", 60f, true, ThrowToHost(), after: "pickup");
        // Its own Compass, never mpItem: holster still finds the thrown one where throw left it.
        yield return MpStep("vr.249b-mp-button-throw", 90f, true, MpButtonThrowAim());
        yield return MpStep("vr.321b-mp-drop-on-friend", 120f, true, MpDropOnFriendFoot());
        yield return MpStep("eat", 150f, true, Eat());
        // 120 s: the walk back from eat's food to the thrown item can be 100 m (MP run 35 timed out at 60 s on it).
        yield return MpStep("holster", 120f, true, Holster());
        // Five walls at 25 s of walk and 21 s of climb each, with room to finish; none reached, two warps and climbs.
        yield return MpStep("climb", 255f, true, MpClimb());
        // Back from a wall it was warped to.
        yield return WarpHome();
        yield return MpStep("two-hand", 90f, true, MpTwoHand());
        yield return MpStep("vr.509b-mp-free-item-prop", 90f, true, MpFreeItemProp());
        // #453: a rope B owns, taken by reach and by pointing.
        yield return MpStep("rope-remote-grab", 90f, true, MpRopeRemoteGrab());
        yield return MpStep("feed", 180f, true, Feed());
        yield return MpStep("feed-fetch-front", 90f, true, FeedFetchFront());
        yield return MpStep("feed-held-ahead", 120f, true, FeedHeldAhead());
        yield return MpStep("feed-bag-aside", 180f, true, FeedBagAside());
        yield return MpStep("feed-side", 120f, true, FeedFromSide());
        yield return MpSocialSteps();
        MpFinish("script done");
    }

    /// <summary>
    /// <c>vr.306-glance-peer</c>: A glances 70 degrees, holding each under <see cref="BodyTurn.NeckLimit"/> so its body
    /// stays on its heading, and names when it held in the checkpoint's <c>glances</c> (Unix seconds, from once the pose
    /// buffer has caught up). A modded B logs the bend of A's copy, which faces the look (CharacterSyncer.cs:33-55), and
    /// mp-check judges it there: read on the look, the head asks that copy for 0.27 m. Each whole glance, 0 to 1.05 s,
    /// is also a peer window (<see cref="PeerOpen"/>): B's copy sampler reads it for <c>vr.306-vanilla</c>,
    /// <c>I8</c> and <c>I14-glance</c>. B shoots the first glance held at 0.8 s (C28). A fails only if its body came
    /// along, which would prove nothing.
    /// </summary>
    IEnumerator MpGlancePeer()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var driver = AvatarPoseDriver.Of(c);
        var home = CaseHome(rig);
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        var forward = level * Vector3.forward;
        var windows = new List<string>();
        float leastOff = 180f;
        float ownBend = 0f;
        PeerBegin(c, "vr.306-glance-peer");
        bool shotHeld = false;
        for (int i = 0; i < 4; i++)
        {
            float t0 = Now;
            double from = 0d;
            PeerOpen(F($"glance-{i + 1}"));
            while (Now - t0 < 2.6f)
            {
                float t = Now - t0;
                ScriptGlance(home, level, forward, t, 0.7f);
                yield return null;
                if (peerWindow != null && Now - t0 >= 1.05f)
                    PeerClose();
                if (!shotHeld && t >= 0.8f)
                {
                    shotHeld = true;
                    StartCoroutine(PeerShot("C28-held-glance"));
                }
                if (t is <= 0.6f or >= 1.05f)
                    continue;
                if (from == 0d)
                    from = Unix;
                leastOff = Mathf.Min(
                    leastOff,
                    Mathf.Abs(
                        Mathf.DeltaAngle(
                            Rig.RigDriver.BodyHeading(c, 0f),
                            Rig.RigDriver.LookHeading(c, 0f)
                        )
                    )
                );
                ownBend = Mathf.Max(ownBend, driver.LeanDegrees);
                if (Now - t0 >= 1.05f)
                    windows.Add(
                        "["
                            + from.ToString("0.###", CultureInfo.InvariantCulture)
                            + ","
                            + Unix.ToString("0.###", CultureInfo.InvariantCulture)
                            + "]"
                    );
            }
        }
        ReleaseHead();
        cpExtra["glances"] = "[" + string.Join(",", windows) + "]";
        string note = F($"body stayed {leastOff:0} deg off the glance, own bend {ownBend:0.0} deg");
        if (leastOff < 40f)
            Fail(
                note + ", want 40 deg: the body came with the head, so a peer's copy proves nothing"
            );
        else
            stepNote = note;
    }

    // ---------------------------------------------------------------- peer windows

    /// <summary>How often (s) A traces itself inside a peer window, for mp-check's time-aligned compares.</summary>
    const float PeerTraceInterval = 0.02f;

    /// <summary>A peer window samples for at most this long (s) on A, so a step that stopped mid-window cannot leave
    /// its trace running.</summary>
    const float PeerWindowMost = 60f;

    readonly List<string> peerWindows = new();
    readonly Dictionary<string, string> peerFields = new(StringComparer.Ordinal);
    string peerStep;
    string peerWindow;
    int peerWindowId;
    double peerFrom;
    Vector3 peerHip0;
    StringBuilder peerTrace;
    readonly List<int> peerPushIx = new();

    // Per push in peerPushIx: it reached peers as a slide, no move bits (#50).
    readonly List<bool> peerPushSlid = new();
    int peerPushSeen;

    /// <summary>The step's peer windows start; each later goes into its checkpoint's <c>windows</c>.</summary>
    void PeerBegin(Character c, string step)
    {
        peerWindows.Clear();
        peerStep = step;
        peerWindow = null;
        peerWindowId++;
        mpPeer = c;
    }

    Character mpPeer;

    /// <summary>
    /// Opens a named peer window: B's copy sampler logs A's copy every frame from now (a
    /// <see cref="MpRequest.CopyWindow"/> request, not waited on), and A traces its own target bend
    /// (<see cref="AvatarPoseDriver.LeanDegrees"/>), level hip and physical torso-hip offset every
    /// <see cref="PeerTraceInterval"/> until <see cref="PeerClose"/>.
    /// </summary>
    void PeerOpen(string name)
    {
        if (peerWindow != null)
            PeerClose();
        peerWindow = name;
        peerFrom = Unix;
        peerHip0 = PeerHip(mpPeer);
        peerTrace = new StringBuilder();
        peerFields.Clear();
        peerPushIx.Clear();
        peerPushSlid.Clear();
        peerPushSeen = StanceCounters.Pushes;
        int id = ++peerWindowId;
        if (!SendRequest(MpRequest.WindowLine(++mpRequestId, Unix, peerStep, name), out var error))
            Plugin.Log.LogWarning($"[mptest] peer window {name}: request not written: {error}");
        StartCoroutine(PeerTraceLoop(id));
    }

    /// <summary>A field of the open window (raw JSON).</summary>
    void PeerField(string key, string json) => peerFields[key] = json;

    /// <summary>Records a stance push started since the last sample with its index in its walk, so mp-check can tell
    /// B's first-push episodes from follow-ups (B sees only input runs), and whether it slid for peers (#50). The latest
    /// push's slide is re-read on every sample: a push can switch to stepping mid-push, and the verdict holds until the
    /// next push, which a settle of at least the coast keeps past one trace interval.</summary>
    void PeerPushSample()
    {
        bool slid = !LocomotionInput.StancePushStepped;
        if (StanceCounters.Pushes > peerPushSeen)
        {
            peerPushIx.Add(LocomotionInput.StancePushes);
            peerPushSlid.Add(slid);
            peerPushSeen = StanceCounters.Pushes;
        }
        else if (peerPushSlid.Count > 0)
            peerPushSlid[peerPushSlid.Count - 1] = slid;
    }

    /// <summary>Closes the open window: its name, Unix span, A's level hip at both ends, the trace, A's pushes
    /// (<c>pushIx</c>, their walk indices, and <c>slid</c>, whether each slid for peers) and its fields go into the
    /// checkpoint's <c>windows</c>, and B samples on for its short tail.</summary>
    void PeerClose()
    {
        if (peerWindow == null)
            return;
        // A push raised after the trace loop's last sample.
        PeerPushSample();
        var hip = PeerHip(mpPeer);
        var j = new JsonLine()
            .Raw("pushIx", "[" + string.Join(",", peerPushIx) + "]")
            .Raw("slid", SlidJson())
            .Str("n", peerWindow)
            .Num("from", peerFrom)
            .Num("to", Unix)
            .Raw("hip0", "[" + F(peerHip0.x) + "," + F(peerHip0.z) + "]")
            .Raw("hip1", "[" + F(hip.x) + "," + F(hip.z) + "]")
            .Raw("tr", "[" + peerTrace + "]");
        foreach (var kv in peerFields)
            j.Raw(kv.Key, kv.Value);
        peerWindows.Add(j.ToString());
        cpExtra["windows"] = "[" + string.Join(",", peerWindows) + "]";
        peerWindow = null;
        peerWindowId++;
        if (!SendRequest(MpRequest.WindowLine(++mpRequestId, Unix, peerStep, null), out var error))
            Plugin.Log.LogWarning($"[mptest] peer window close: request not written: {error}");
    }

    /// <summary>The window's <c>slid</c> array, as JSON booleans.</summary>
    string SlidJson()
    {
        var sb = new StringBuilder("[");
        for (int i = 0; i < peerPushSlid.Count; i++)
            sb.Append(i > 0 ? "," : "").Append(peerPushSlid[i] ? "true" : "false");
        return sb.Append(']').ToString();
    }

    /// <summary>A's trace in the open window: [Unix, bend, hip x, hip z, torso-hip x, torso-hip z, chest
    /// pitch] per sample.</summary>
    IEnumerator PeerTraceLoop(int id)
    {
        float end = Now + PeerWindowMost;
        while (peerWindowId == id && Now < end)
        {
            PeerPushSample();
            var c = mpPeer;
            var driver = c != null ? AvatarPoseDriver.Of(c) : null;
            // A non-finite value would make the whole checkpoint file unreadable to mp-check's jq.
            if (
                driver != null
                && c.refs.hip != null
                && c.refs.hip.Rig != null
                && float.IsFinite(driver.LeanDegrees)
            )
            {
                var hip = c.refs.hip.Rig.position;
                bool hasTorso =
                    c.refs.ragdoll.partDict.TryGetValue(BodypartType.Torso, out var t)
                    && t.Rig != null;
                var torso = hasTorso ? t.Rig.position - hip : Vector3.zero;
                // Degrees, down positive, as B reads its copy's (Observer.PeakXR.cs Pitch).
                float chest = hasTorso
                    ? -Mathf.Asin(Mathf.Clamp(t.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg
                    : 0f;
                peerTrace
                    .Append(peerTrace.Length > 0 ? "," : "")
                    .Append('[')
                    .Append(Unix.ToString("0.###", CultureInfo.InvariantCulture))
                    .Append(',')
                    .Append(F(driver.LeanDegrees))
                    .Append(',')
                    .Append(F(hip.x))
                    .Append(',')
                    .Append(F(hip.z))
                    .Append(',')
                    .Append(F(torso.x))
                    .Append(',')
                    .Append(F(torso.z))
                    .Append(',')
                    .Append(F(chest))
                    .Append(']');
            }
            yield return Wait(PeerTraceInterval);
        }
    }

    static Vector3 PeerHip(Character c) =>
        c != null && c.refs.hip != null && c.refs.hip.Rig != null
            ? c.refs.hip.Rig.position
            : Vector3.zero;

    static string Span(double from, double to) =>
        "["
        + from.ToString("0.###", CultureInfo.InvariantCulture)
        + ","
        + to.ToString("0.###", CultureInfo.InvariantCulture)
        + "]";

    /// <summary>B shoots A 0.2 s after the stance walk's next push starts (a stride under way), if one starts within
    /// <paramref name="most"/> s. Not waited on.</summary>
    IEnumerator PeerShotOnPush(int before, string tag, float most)
    {
        float end = Now + most;
        while (StanceCounters.Pushes <= before && Now < end)
            yield return null;
        if (StanceCounters.Pushes <= before)
            yield break;
        yield return Wait(0.2f);
        yield return PeerShot(tag);
    }

    /// <summary>
    /// <c>vr.316-peer-stance</c> (#169 M0, judged by mp-check only): named peer windows (<see cref="PeerOpen"/>)
    /// for a 90 degree snap with an item in hand, a glance from a 0.1 m rest, a held 90 degree turn, a 0.12 m held
    /// offset through a 1 s stick walk, 70 degrees at 20 deg/s, four 30 degree snaps, a 0.1 m held lean, a 0.3 m held
    /// lean with its step, a -60 look and back, a 0.6 m room walk, B walking into A for 2 s
    /// (<see cref="MpRequest.WalkInto"/>), B standing on A (<see cref="MpRequest.StandOn"/>), and last the
    /// <c>push-response</c> window, the step response's two-client window. The item snap goes first: fetching the item walks with the head
    /// free, and the scripted head is set up once after it. C29-C34. A judges nothing here; a request B refuses only
    /// logs, so every window still reaches mp-check.
    /// </summary>
    IEnumerator MpPeerStance()
    {
        // The item first, with the head free: the host spawns one at A's feet and A picks it up as a player does.
        yield return FreeHands();
        string itemNote = null;
        if (stepOk)
        {
            yield return GrabReachable(
                _ => true,
                null,
                NearItems,
                3,
                nextOnMiss: true,
                spawn: MpFood
            );
            itemNote = stepSkip ?? (stepOk ? null : failNote);
            stepSkip = null;
            failNote = null;
            stepOk = true;
        }
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = LevelNow();
        var forward = level * Vector3.forward;
        var right = level * Vector3.right;
        var hands = HandsNow();
        ScriptHead(home, level);
        PeerBegin(c, "vr.316-peer-stance");

        // A 90 degree snap with the item in hand (C32).
        PeerOpen("snap-item");
        PeerField(
            "item",
            new JsonLine().Str("s", HeldItem() != null ? HeldItem().name : null).ToString()[5..^1]
        );
        if (itemNote != null)
            PeerField("itemNote", new JsonLine().Str("s", itemNote).ToString()[5..^1]);
        yield return Snap(c, rig, 90f, _ => { });
        yield return Wait(1.5f);
        yield return PeerShot("C32-snap-item");
        yield return Wait(0.5f);
        PeerClose();

        // B's copy of the arms, for the eye (#199): the item at A's face, then both arms out to the sides.
        if (HeldItem() != null)
        {
            var face = ArmPoseOf("face");
            var low = ArmPoseOf("hips");
            bool left = LocalHold.ItemInLeftHand;
            yield return EaseHands(home, level, left ? face : low, left ? low : face, 0.8f);
            yield return Wait(0.8f);
            yield return PeerShot("C36-item-face");
            yield return Wait(0.7f);
            yield return MoveHead(home, level, hands, Vector3.zero, Vector3.zero, 0.3f);
        }
        yield return MpDropHeld();
        yield return EaseHands(home, level, ArmPoseOf("out-side"), 0.8f);
        yield return Wait(0.8f);
        yield return PeerShot("C37-arms-out");
        yield return Wait(0.7f);
        yield return MoveHead(home, level, hands, Vector3.zero, Vector3.zero, 0.3f);
        yield return StanceSettle();

        // A glance from a 0.1 m rest.
        var held = forward * 0.1f;
        yield return MoveHead(home, level, hands, Vector3.zero, held, 0.6f);
        yield return StanceSettle();
        PeerOpen("glance-rest");
        yield return Glance(home + held, level, forward);
        yield return Wait(1f);
        PeerClose();
        yield return MoveHead(home, level, hands, held, Vector3.zero, 0.6f);
        yield return StanceSettle();

        // A held 90 degree turn (C29 2.5 s after the head stops).
        PeerOpen("held-turn");
        yield return TurnHead(home, level, hands, 0f, 90f, 0f);
        yield return Wait(2.5f);
        yield return PeerShot("C29-held-turn");
        yield return Wait(0.5f);
        PeerClose();
        yield return TurnHead(home, level, hands, 90f, 0f, 0f);
        yield return StanceSettle();

        // A 0.12 m held offset through a 1 s stick walk: the copy's input only while the stick is held.
        var offset = forward * 0.12f;
        yield return MoveHead(home, level, hands, Vector3.zero, offset, 0.6f);
        yield return StanceSettle();
        PeerOpen("stick-walk");
        yield return Wait(0.5f);
        double stick0 = Unix;
        bool stickHand = !VRInput.LeftHanded;
        Script(stickHand).Stick = new Vector2(0f, 1f);
        yield return Wait(1f);
        Script(stickHand).Stick = Vector2.zero;
        PeerField("stick", Span(stick0, Unix));
        yield return Wait(3f);
        PeerClose();
        yield return MoveHead(home, level, hands, offset, Vector3.zero, 0.6f);
        yield return StanceSettle();

        // 70 degrees at 20 deg/s.
        PeerOpen("slow-turn");
        yield return TurnHead(home, level, hands, 0f, 70f, 20f);
        yield return Wait(1f);
        PeerClose();
        yield return TurnHead(home, level, hands, 70f, 0f, 0f);
        yield return StanceSettle();

        // Four 30 degree snaps (C32).
        PeerOpen("snaps");
        for (int i = 0; i < 4; i++)
            yield return Snap(c, rig, 30f, _ => { });
        yield return Wait(1.5f);
        yield return PeerShot("C32-snaps");
        yield return Wait(0.5f);
        PeerClose();
        yield return StanceSettle();

        // A 0.1 m held lean: inside the band, no input and no hip motion.
        var small = Lean(forward, 0.1f);
        PeerOpen("lean-0.1");
        yield return MoveHead(home, level, hands, Vector3.zero, small, 0.5f);
        yield return Wait(4f);
        PeerClose();
        yield return MoveHead(home, level, hands, small, Vector3.zero, 0.5f);
        yield return StanceSettle();

        // A 0.3 m held lean (about 0.36 x scale of debt, past AtOnce, so a stepped push; slid says) with its step (C30
        // mid-step and at rest).
        var lean = Lean(forward, 0.3f);
        PeerOpen("lean-0.3");
        StartCoroutine(PeerShotOnPush(StanceCounters.Pushes, "C30-mid-step", StanceDelay + 4f));
        yield return MoveHead(home, level, hands, Vector3.zero, lean, 0.6f);
        yield return Wait(StanceDelay + 0.5f);
        yield return StanceSettle();
        yield return PeerShot("C30-rest");
        yield return Wait(0.5f);
        PeerClose();
        yield return MoveHead(home, level, hands, lean, Vector3.zero, 0.6f);
        yield return StanceSettle();

        // A -60 look and back: a step back and a step forward, each sliding or stepping as slid records (C31 at -60
        // after the step back).
        PeerOpen("look-down");
        yield return PitchHead(home, level, 0f, 60f, 0.6f);
        yield return StanceSettle();
        double hold0 = Unix;
        yield return PeerShot("C31-look-down");
        yield return Wait(1f);
        PeerField("hold", Span(hold0, Unix));
        yield return PitchHead(home, level, 60f, 0f, 0.6f);
        yield return StanceSettle();
        PeerClose();

        // A 0.6 m room walk at 0.6 m/s (C33 mid-walk).
        var side = right * 0.6f;
        PeerOpen("room-walk");
        StartCoroutine(PeerShotOnPush(StanceCounters.Pushes, "C33-room-walk", StanceDelay + 4f));
        yield return MoveHead(home, level, hands, Vector3.zero, side, 1f, linear: true);
        yield return StanceSettle();
        PeerClose();
        yield return MoveHead(home, level, hands, side, Vector3.zero, 1f, linear: true);
        yield return StanceSettle();

        // B walks into A, then stands on A (C34): A's I10.
        yield return WalkTo(HostCenter, 1.2f, false);
        yield return StanceSettle();
        yield return PeerContact(
            c,
            "walk-into",
            Ask(MpRequest.WalkInto, optional: true),
            "C34-walk-into"
        );
        yield return StanceSettle();
        yield return PeerContact(c, "stand-on", HostOntoA(optional: true), null);
        yield return StanceSettle();

        yield return PeerPushResponse(c);
        ReleaseHead();
        stepNote = F(
            $"{peerWindows.Count} peer windows{(itemNote != null ? "; item: " + itemNote : "")}"
        );
    }

    /// <summary>
    /// A contact window: <paramref name="request"/> has the host walk into A for 2 s, or stand on A, and
    /// over the 2 s and the 3 s after A records its I10 terms: the view's level travel less the body's
    /// (<c>viewGap</c>), the body's own travel, the stance walk's pushes and whether the body hold stood against B
    /// (<c>held</c>). The hold of A's own resting lean, on until B arrives, is none of B's: it counts once the contact is
    /// 0.1 s old (in b62 a lean of 3 to 7 degrees kept it on before the touch in three windows of eight, #347).
    /// </summary>
    IEnumerator PeerContact(Character c, string name, IEnumerator request, string shot)
    {
        var rig = VRRig.Instance;
        var driver = AvatarPoseDriver.Of(c);
        PeerOpen(name);
        // A hosting A warps B itself, at once, while B opens the window on its next poll of the request file (0.25 s).
        if (PhotonNetwork.IsMasterClient)
            yield return Wait(0.5f);
        var view0 = rig.Head.position;
        var body0 = RigDriver.ViewRoot(c);
        var held0 = RigDriver.ViewHeld;
        int pushes = StanceCounters.Pushes;
        bool hold = false;
        float touchedAt = float.NaN;
        bool touched = false;
        yield return request;
        PeerField("asked", AskFailed ? "false" : "true");
        float t0 = Now;
        while (Now - t0 < 5f)
        {
            // Until B is out of reach too: the mark lapses 3 s after the last one it saw, and the hold's own gate reads it,
            // so a hold that comes back on with B still against A must count.
            if (
                !LocomotionInput.OutsideNow
                && (
                    float.IsNaN(touchedAt)
                    || Host() is not { } by
                    || FlatDistance(c.Center, by.Center) > MpPlayerRoom
                )
            )
                touchedAt = float.NaN;
            else if (float.IsNaN(touchedAt))
                touchedAt = Now;
            touched |= !float.IsNaN(touchedAt);
            hold |= Now - touchedAt > 0.1f && driver != null && driver.BodyHeld;
            if (shot != null && Now - t0 >= 2f)
            {
                StartCoroutine(PeerShot(shot));
                shot = null;
            }
            yield return null;
        }
        var body = RigDriver.ViewRoot(c) - body0;
        // A view the hold kept off the body before the contact may come back onto it (b66: 0.056 m held at the start, let go
        // as B pushed, read as a gap of 0.052).
        var apart = rig.Head.position - view0 - body;
        PeerField("viewGap", F(Mathf.Min(LevelOf(apart), LevelOf(apart + held0))));
        PeerField("bodyTravel", F(LevelOf(body)));
        PeerField(
            "pushes",
            (StanceCounters.Pushes - pushes).ToString(CultureInfo.InvariantCulture)
        );
        PeerField("held", hold ? "true" : "false");
        PeerField("touched", touched ? "true" : "false");
        PeerClose();
    }

    /// <summary>
    /// vr.316's last window, <c>push-response</c> (the step response's two-client window): with the body held still
    /// (<see cref="HoldBodyStill"/>) so the stance walk cannot push, four stick pushes through
    /// <see cref="LocomotionInput.TestPush"/>, forward: 0.5 for 0.15 s and 0.3 s, 1.0 for 0.15 s and 0.3 s, each from a
    /// still stand, 3 s apart. The window's <c>pushes</c> names each (Unix start, input, seconds, A's own mass-centre
    /// travel at its end and 1.5 s later) so mp-check aligns B's copy with it (<c>vr.313-copy</c>).
    /// </summary>
    IEnumerator PeerPushResponse(Character c)
    {
        if (LocomotionConfig.LeanRadiusSetting == null)
        {
            stepExtras.Add("push-response: player.locomotion missing");
            yield break;
        }
        HoldBodyStill();
        PeerOpen("push-response");
        var pushes = new List<string>();
        foreach (
            var (input, seconds) in new[] { (0.5f, 0.15f), (0.5f, 0.3f), (1f, 0.15f), (1f, 0.3f) }
        )
        {
            yield return StillStand(c, 3f);
            var root0 = RigDriver.ViewRoot(c);
            double at = Unix;
            float t0 = Now;
            LocomotionInput.TestPush(new Vector2(0f, input), seconds);
            yield return Wait(seconds);
            float end = LevelOf(RigDriver.ViewRoot(c) - root0);
            yield return Wait(1.5f);
            float late = LevelOf(RigDriver.ViewRoot(c) - root0);
            pushes.Add(
                "["
                    + at.ToString("0.###", CultureInfo.InvariantCulture)
                    + ","
                    + F(input)
                    + ","
                    + F(seconds)
                    + ","
                    + F(end)
                    + ","
                    + F(late)
                    + "]"
            );
            yield return Wait(3f - (Now - t0));
        }
        PeerField("pushes", "[" + string.Join(",", pushes) + "]");
        PeerClose();
        LocomotionInput.BodyFollows = true;
    }

    /// <summary>
    /// <c>vr.314-idle-eyes</c> on an MP run: the single-player probe's <see cref="IdleEyes"/> with B's shot
    /// of the item idle (C35), and A's own idle index after it in the checkpoint (<c>idle</c>), which mp-check compares
    /// with the idle A's copy plays on B (<c>vr.314-peer-idle</c>).
    /// </summary>
    IEnumerator MpIdleEyes()
    {
        Character c = null;
        yield return CaseSetup(x => c = x);
        if (c == null)
            yield break;
        ScriptHead(CaseHome(VRRig.Instance), LevelNow());
        yield return IdleEyes(peerShot: true);
        ReleaseHead();
        // decomp: CharacterAnimations.cs:27, the idle index it plays with empty hands.
        idleIndex ??= GameMember.Field<CharacterAnimations, int>("_idle");
        cpExtra["idle"] = idleIndex(c.refs.animations).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The feed step <see cref="FeedTrace"/> follows; null between them.</summary>
    string feedTraceStep;

    /// <summary>
    /// #112: ten times a second through a feed step, its staging and every step-in, one <c>[mptest] feed-trace</c> line:
    /// the host's centre and mouth, A's body, eye and view-body offset, whether A's stance walks, and the held food's
    /// gap to the host's mouth, by its nearest point and at its place on the controller. The b66 c1 log could not tell
    /// whether the host or A's view moved away while three step-ins left A's eye 1.19 m from the mouth.
    /// </summary>
    IEnumerator FeedTrace(string id)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        while (feedTraceStep == id && c != null && rig != null)
        {
            var host = Host();
            var item = HeldItem();
            string food = "none";
            if (host != null && item != null)
            {
                var mouth = HostPart(host, BodypartType.Head);
                food = F(
                    $"{item.name} {Social.SocialHands.FeedGap(item, mouth):0.00} m, place {Social.SocialHands.FeedPlaceGap(item, mouth):0.00} m"
                );
            }
            var off = RigDriver.HeadOffBody;
            Plugin.Log.LogInfo(
                F(
                    $"[mptest] feed-trace {id} {Now:0.00}: host {(host != null ? host.Center : Vector3.zero)} mouth {(host != null ? HostPart(host, BodypartType.Head) : Vector3.zero)}, A body {c.Center} eye {rig.Head.position} view-body ({off.x:0.00}, {off.z:0.00}), walking {RigDriver.StanceWalking}, food {food}"
                )
            );
            yield return Wait(0.1f);
        }
    }

    /// <summary>One checkpoint: the step, then its line in a-checkpoints.jsonl, a screenshot, a short still hold and
    /// the hands back at rest. A passed step keeps its grips while an item is held; with the hands empty, and after a failed
    /// or skipped step, both open, so no step starts with a grip the one before left closed (#332: vr.314's apple was
    /// destroyed in a closed hand, and luggage's grip on the lid was then no new press).</summary>
    IEnumerator MpStep(string id, float timeout, bool vr, IEnumerator body, string after = null)
    {
        // Left out, not skipped: no checkpoint, which mp-check knows from the join's list.
        if (mpChosen != null && Array.IndexOf(mpChosen, id) < 0)
            yield break;
        cpExtra.Clear();
        cpItemId = -1;
        string skip =
            vr && !VRSession.Active ? "VR not active"
            : after != null && !StepPassed(after)
                ? SelfTestReport.CouldNotSetUp(
                    after + " did not pass, and this step carries on its item"
                )
            : null;
        if (skip != null)
        {
            Skip(id, skip);
            WriteCheckpoint(id, "skip", skip);
            yield break;
        }
        if (vr && MpReady && MpSteps.MpId(id).StartsWith("feed", StringComparison.Ordinal))
        {
            // #112's trace looks for B moving away, which the dummy cannot do: two clients only.
            if (MpDirectory != null)
            {
                feedTraceStep = id;
                StartCoroutine(FeedTrace(id));
            }
            yield return Guard(HostOnOpenGround(id), Now + 30f, _ => { });
        }
        // #145: B traces its copy's hand targets every frame through these steps and their checkpoint (the window ends
        // at B's next checkpoint). No window of A's: mp-check judges nothing new.
        if (MpSteps.MpId(id) is "walk-to-host" or "two-hand" && MpDirectory != null)
            SendRequest(MpRequest.WindowLine(++mpRequestId, Unix, id, "hands"), out _);
        yield return Run(id, timeout, vr && MpReady ? MpSettled(body) : body);
        feedTraceStep = null;
        // What the step pinned (a setting, the scripted head) goes back on a pass, a failure or a timeout, as the
        // single-player steps' Restoring does.
        var restore = bodyRestore;
        bodyRestore = null;
        restore?.Invoke();
        if (peerWindow != null)
            PeerClose();
        var r = report.Steps[report.Steps.Count - 1];
        // A step that did not pass lets go of what it holds before the hands move again: no later step carries it on
        // (StepPassed), and food left in hand fed the host as the next step walked in (MP run 16, #100).
        if ((!r.Passed || r.Skipped) && HeldItem() != null)
            yield return Guard(TapDrop(), Now + 1f, _ => { });
        if (vr)
        {
            // The checkpoint compares hands at rest, and a stance walk swings both of them in the body frame (#145: regroup
            // written during a push and read 0.32 m off; they matched within a second).
            yield return WaitStanceQuiet();
            Extra(
                "stance",
                F(
                    $"stance {(RigDriver.StanceWalking || LocomotionInput.StanceOwed ? "still walking" : "quiet")} after {stanceWaited:0.00} s"
                )
            );
            yield return HandClearOfBodies();
            if (HeldItem() != null)
            {
                yield return HoldingHandSettled();
                yield return HandClearOfReach();
            }
            else
                yield return FreeHandsSettled();
        }
        WriteCheckpoint(
            id,
            r.Skipped ? "skip"
                : r.Passed ? "pass"
                : "fail",
            r.Note
        );
        yield return ShotNow("checkpoint");
        yield return Witness("checkpoint");
        // The hold gives B time to sample the checkpoint; the dummy run has no B and no checkpoint file.
        if (cpPath != null)
            yield return Wait(CheckpointHold);
        if (VRInput.TestOverride == applyHands)
            yield return Guard(
                r.Passed && HeldItem() != null ? MpRest() : HandsRelease(),
                Now + 3f,
                _ => { }
            );
        if (vr && MpReady)
        {
            yield return Guard(BackToHost(id), Now + MpBackSeconds, _ => { });
            Script(!VRInput.LeftHanded).Stick = Vector2.zero;
        }
    }

    /// <summary>Farther than this (m, level) from the host after a step, A walks back before the next.</summary>
    const float MpBackFar = 5f;

    /// <summary>How long (s) the walk back after a step may take.</summary>
    const float MpBackSeconds = 45f;

    /// <summary>
    /// A step that left A far from the host (a fetch, a lip, a timeout mid-walk) walks back, as regroup does, so one
    /// long walk does not fail every step after it (MP run 15, #103: eat walked 175 m off, and reach-deny to carry all
    /// failed "stuck 177.7 m short").
    /// </summary>
    IEnumerator BackToHost(string after)
    {
        var host = Host();
        var c = Character.localCharacter;
        // A warp home is owed (the step timed out or ended at a far spot): that moves A, not a walk of up to 550 m.
        if (host == null || c == null || warpHome != null)
            yield break;
        float from = FlatDistance(c.Center, host.Center);
        if (from <= MpBackFar)
            yield break;
        // With something in hand, out of reach of the host's mouth: a first-aid kit carried back chest to chest rested at it
        // and was used on the host before the drop step could drop it (b66).
        yield return MpWalkAround(HostCenter, HeldItem() != null ? 2.5f : 1.5f, 15f, 3);
        Plugin.Log.LogInfo(
            F(
                $"[mptest] back to the host after {after}: from {from:0.0} m to {FlatDistance(c.Center, HostCenter()):0.0} m"
            )
        );
    }

    /// <summary>
    /// The online counterpart of the self-test's <see cref="Settle"/>, without warps (nothing here warps online): A
    /// awake (the game's own revive on its own character), pause closed, buttons and sticks at rest, any head dip
    /// undone, then the rig recentred and the body grounded, under its own control (not ragdolled or climbing) and
    /// still for <see cref="StillWindow.Required"/>. A body that never settles fails the step with the reason, so a step never
    /// starts on a body a previous step left falling, sliding or in the detached ragdoll view (MP run 7: holster and
    /// climb ran with the view 2.9 m behind the torso).
    /// </summary>
    IEnumerator MpSettled(IEnumerator body)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (c == null || rig == null)
        {
            Fail("not settled: no character or rig");
            yield break;
        }
        if (c.data.dead || c.data.fullyPassedOut)
        {
            Wake(c);
            yield return WaitFor(() => !c.data.dead && !c.data.fullyPassedOut, 5f);
        }
        ClosePause();
        // No glance carried over from the step before (MP run 18: reach-deny's glance at the hand held into reach).
        EndGlance();
        FreeTurn(true);
        FreeTurn(false);
        Calm(ref scriptLeft);
        Calm(ref scriptRight);
        if (VRInput.TestOverride != null && VRInput.TestOverride != applyHands)
            VRInput.TestOverride = applyHands;
        // A climb left on: let go, the body drops to its feet.
        if (c.data.isClimbingAnything)
        {
            scriptLeft.Grip = scriptRight.Grip = 0f;
            yield return WaitFor(() => !c.data.isClimbingAnything, 3f);
        }
        // Hands back to rest in front of the head as it is now (grips kept, so a held item stays held).
        yield return MpRest();
        // Sloped ground keeps a standing body sliding; offline the settle warps to a flat home spot, online A walks.
        yield return MpFlatGround(c);
        yield return SettleRecenter(rig);
        if (!stepOk)
            yield break;
        yield return MpStandStill(c);
        if (mpStill)
        {
            yield return body;
            yield break;
        }
        // Not still: a body that is down, ragdolled, airborne or climbing would make the step meaningless, so it
        // fails; a body that only drifts starts the step anyway with the reason in the note (MP run 7 passed 19
        // steps with no settle at all; the settle must not become the failure).
        var d = c.data;
        if (!d.isGrounded || d.currentRagdollControll < 0.9f || d.isClimbingAnything || d.passedOut)
        {
            Fail("not settled: " + mpStillNote);
            yield break;
        }
        Note("started unsettled: " + mpStillNote);
        yield return body;
    }

    bool mpStill;
    string mpStillNote;

    /// <summary>Online stillness: the offline settle's own rule (<see cref="StillTick"/>), up to 6 s.</summary>
    IEnumerator MpStandStill(Character c)
    {
        mpStill = false;
        stillWindow.Reset();
        System.Array.Clear(blocked, 0, blocked.Length);
        standFrames = 0;
        hipPeak = 0f;
        float end = Now + 6f;
        string why = "never checked";
        while (Now < end)
        {
            if (StillTick(c, out var now))
            {
                mpStill = true;
                yield break;
            }
            if (now != null)
                why = now;
            yield return null;
        }
        mpStillNote = F(
            $"{why}; hip net travel {stillWindow.Drift:0.000} m in the last window, still {stillWindow.StillFor:0.00} s, speed peak {hipPeak:0.00} m/s, at {c.Center}"
        );
    }

    /// <summary>Steepest ground (deg) the MP settle stands on; past it A walks to flatter ground nearby.</summary>
    const float MpFlatSlope = 15f;

    /// <summary>
    /// When the ground under A slopes past <see cref="MpFlatSlope"/>, walks to the nearest flatter, open spot found
    /// 1.5 or 3 m around A (a terrain ray down, the normal's tilt, nothing at chest height). Nothing found: stays.
    /// </summary>
    IEnumerator MpFlatGround(Character c)
    {
        if (Slope(c.Center) <= MpFlatSlope)
            yield break;
        Vector3? best = null;
        float bestSq = float.MaxValue;
        foreach (float r in new[] { 1.5f, 3f })
        {
            for (int i = 0; i < 8; i++)
            {
                var dir = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward;
                var probe = c.Center + dir * r;
                if (
                    Slope(probe) > MpFlatSlope
                    || Physics.CheckSphere(
                        probe,
                        0.3f,
                        HelperFunctions.terrainMapMask,
                        QueryTriggerInteraction.Ignore
                    )
                )
                    continue;
                float sq = (probe - c.Center).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    best = probe;
                }
            }
            if (best != null)
                break;
        }
        if (best is not { } spot)
        {
            Note($"ground slopes {Slope(c.Center):0} deg and no flat spot within 3 m");
            yield break;
        }
        yield return WalkTo(() => spot, 0.3f, false);
    }

    /// <summary>Tilt (deg) of the terrain under <paramref name="from"/>; 90 with no ground within 3 m.</summary>
    static float Slope(Vector3 from) =>
        Terrain(from, Vector3.down, 3f, out var hit) ? Vector3.Angle(hit.normal, Vector3.up) : 90f;

    /// <summary>Both empty hands on their tracked poses (up to 1.5 s), named in the checkpoint's <c>settle</c>.</summary>
    IEnumerator FreeHandsSettled()
    {
        var c = Character.localCharacter;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (driver == null)
            yield break;
        float Gap(bool left) =>
            driver.HandTarget(left, out var target)
                ? Vector3.Distance(
                    c.refs
                        .ragdoll
                        .partDict[left ? BodypartType.Hand_L : BodypartType.Hand_R]
                        .Rig
                        .position,
                    target
                )
                : float.PositiveInfinity;
        float start = Now;
        yield return WaitFor(
            () => Gap(true) <= HandSettledGap && Gap(false) <= HandSettledGap,
            1.5f
        );
        Extra(
            "settle",
            F(
                $"free hands after {Now - start:0.00} s: left {Gap(true):0.00} m, right {Gap(false):0.00} m off their tracked hands"
            )
        );
    }

    /// <summary>Until the stance walk has stepped the body under the view, up to 3 s: it moves the body and swings both
    /// arms (Settle can take over a second), and the wait is <c>stanceWaited</c>.</summary>
    IEnumerator WaitStanceQuiet()
    {
        float start = Now;
        yield return WaitFor(() => StanceQuiet, 3f);
        stanceWaited = Now - start;
    }

    /// <summary>Seconds the last <see cref="WaitStanceQuiet"/> took.</summary>
    float stanceWaited;

    /// <summary>A holding hand's bone off its tracked hand by at most this (m) counts as settled.</summary>
    const float HandSettledGap = 0.1f;

    /// <summary>
    /// Before a checkpoint while A holds an item: wait (1.5 s at most) until A's own holding-hand bone is back on its
    /// tracked hand and the item is welded to it again, so B samples a still hand and not one caught between the hip
    /// slot and rest (MP run 24: the bandage off the weld at 0.40 m and 0.30 m, back at 0.03 m just after the step).
    /// The wait, or its timeout, is the checkpoint's <c>settle</c> note.
    /// </summary>
    IEnumerator HoldingHandSettled()
    {
        var c = Character.localCharacter;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        handSettled = true;
        if (driver == null || c.data.currentItem == null)
            yield break;
        bool left = driver.Pose.ItemInLeftHand;
        var part = c.refs.ragdoll.partDict[left ? BodypartType.Hand_L : BodypartType.Hand_R];
        float Gap() =>
            driver.HandTarget(left, out var target)
                ? Vector3.Distance(part.Rig.position, target)
                : float.PositiveInfinity;
        float start = Now;
        // A pack on its strap never rides the weld (Core ItemFollow.RidesFree): its hand settles on the gap alone.
        bool Settled() =>
            c.data.currentItem == null
            || (
                (c.data.currentItem is Backpack || !driver.HeldReleased) && Gap() <= HandSettledGap
            );
        yield return WaitFor(Settled, 1.5f);
        handSettled = Settled();
        settleNote = handSettled
            ? F($"hand settled after {Now - start:0.00} s")
            : F(
                $"hand not settled after {Now - start:0.00} s (own bone {Gap():0.00} m off its tracked hand, off the weld {driver.HeldReleased})"
            );
        Extra("settle", settleNote);
    }

    /// <summary>A's held item pressed on someone's body keeps A's hand short of its controller (AvatarPoseDriver's body
    /// keep), which only A's copy knows: B draws that hand from the tracked pose and its own copy of the item (#145: 0.39 m
    /// apart with a Passport pressed on the host, 0.02 m at the other checkpoints). The checkpoint compares hands at
    /// rest, so the hand comes back to the side first, and the note says it did.</summary>
    IEnumerator HandClearOfBodies()
    {
        var c = Character.localCharacter;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (driver == null || c.data.currentItem == null || driver.HeldBackBody == null)
            yield break;
        Extra("kept", true);
        yield return CarryFoodBack(driver.Pose.ItemInLeftHand);
        yield return Wait(PeerCopyLag);
    }

    /// <summary>The same for a hand that did not settle: the ground under the item (b62, r4: a dart held low after the
    /// pickup) or the body of a host A stands against (r2, at the spawn) keeps it off its controller on A alone, while B
    /// draws the controller's pose. Back to the side, and settled again.</summary>
    IEnumerator HandClearOfReach()
    {
        var c = Character.localCharacter;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (handSettled || driver == null || c.data.currentItem == null)
            yield break;
        // What held it off stays on the hands line of mp-check: the second settle overwrites the first.
        Extra("kept", settleNote);
        // Chest to chest with the host, the side is against their body too (b66: 0.38 m off beside them).
        if (Host() is { } host && FlatDistance(c.Center, host.Center) < MpSqueezeEye)
        {
            yield return MpStandOff(host);
            // The walk back leaves a stance walk owed, which swings the hands in the body frame (#145).
            yield return WaitStanceQuiet();
        }
        yield return CarryFoodBack(driver.Pose.ItemInLeftHand);
        yield return HoldingHandSettled();
        yield return Wait(PeerCopyLag);
    }

    /// <summary>How long (s) B needs to draw a hand where A has just put it: it draws the copy from a pose buffer, and
    /// compared 0.1 s after the hand moved it still held the old place, 0.28 m off (b66, twice).</summary>
    const float PeerCopyLag = 0.5f;

    /// <summary>How the last <see cref="HoldingHandSettled"/> ended, and its note.</summary>
    bool handSettled;
    string settleNote;

    void WriteCheckpoint(string id, string status, string note)
    {
        // The dummy run (SelfTestRunner.Dummy.cs) has no shared folder.
        if (cpPath == null)
            return;
        var c = Character.localCharacter;
        var held = HeldItem();
        var j = new JsonLine()
            .Str("name", id)
            .Num("t", Unix)
            .Str("status", status)
            .Str("note", note);
        if (mpChosen != null && id == "join")
            j.Raw("only", "[\"" + string.Join("\",\"", mpChosen) + "\"]");
        if (c != null)
        {
            j.Vec("pos", c.Center.x, c.Center.y, c.Center.z)
                .Vec("head", c.Head.x, c.Head.y, c.Head.z)
                .Raw(
                    "look",
                    "["
                        + c.data.lookValues.x.ToString("0.#", CultureInfo.InvariantCulture)
                        + ","
                        + c.data.lookValues.y.ToString("0.#", CultureInfo.InvariantCulture)
                        + "]"
                );
            MpPoseFields(j, c);
        }
        j.Str("item", held != null ? held.name : null)
            .Num("heldId", held != null ? held.itemID : -1)
            .Num(
                "itemId",
                cpItemId >= 0 ? cpItemId
                    : held != null ? held.itemID
                    : -1
            )
            .Str("scene", UnityEngine.SceneManagement.SceneManager.GetActiveScene().name)
            .Num("sent151", MpSendProbe.Sent.TryGetValue(151, out int n) ? n : 0)
            .Num("sentRide", NetPoseSync.RideSent);
        foreach (var kv in cpExtra)
            j.Raw(kv.Key, kv.Value);
        try
        {
            File.AppendAllText(cpPath, j + "\n");
        }
        catch (IOException e)
        {
            Plugin.Log.LogWarning("[mptest] checkpoint write failed: " + e.Message);
        }
    }

    /// <summary>
    /// A's tracked head, its wrist targets (<see cref="AvatarPoseDriver.HandTarget"/>, the bone the tracked hand asks
    /// for) and its own avatar's head and hand bones, in its body frame (<see cref="MpPoseFrame"/>). A modded B writes
    /// A's avatar bones in the same frame, and mp-check --modded-b compares them. Only while the arms follow the pose.
    /// </summary>
    static void MpPoseFields(JsonLine j, Character c)
    {
        var driver = AvatarPoseDriver.Of(c);
        var rig = c.refs.hip != null ? c.refs.hip.Rig : null;
        var parts = c.refs.ragdoll != null ? c.refs.ragdoll.partDict : null;
        if (
            driver == null
            || rig == null
            || parts == null
            || !driver.HasFreshPose
            || driver.ArmsSuspended
            || !AvatarPoseDriver.ArmsTracked(c)
        )
            return;
        var root = new System.Numerics.Vector3(rig.position.x, rig.position.y, rig.position.z);
        float yaw = c.data.lookValues.x;
        void Put(string key, Vector3 w)
        {
            var v = MpPoseFrame.ToFrame(new System.Numerics.Vector3(w.x, w.y, w.z), root, yaw);
            j.Vec(key, v.X, v.Y, v.Z);
        }
        if (driver.Pose.HasHead)
            Put("poseHead", driver.Pose.HeadPosition);
        if (driver.HandTarget(true, out var left))
            Put("poseL", left);
        if (driver.HandTarget(false, out var right))
            Put("poseR", right);
        if (parts.TryGetValue(BodypartType.Head, out var head))
            Put("boneHead", head.Rig.position);
        if (parts.TryGetValue(BodypartType.Hand_L, out var handL))
            Put("boneL", handL.Rig.position);
        if (parts.TryGetValue(BodypartType.Hand_R, out var handR))
            Put("boneR", handR.Rig.position);
        // Which hands hold the item (AvatarPoseDriver.Apply's holding test): their bone, not the tracked pose, is what
        // A's own client shows, since a held item follows the controller free of a hand that cannot reach it.
        bool item = c.data.currentItem != null;
        j.Bool("holdL", item && (driver.Pose.TwoHandHold || driver.Pose.ItemInLeftHand))
            .Bool("holdR", item && (driver.Pose.TwoHandHold || !driver.Pose.ItemInLeftHand))
            // The main grip A chose on it (AvatarPose.GripChoice), which a modded B draws from the pose stream.
            .Num("gripChoice", item ? driver.Pose.GripChoice : 0)
            // The hand a Worn pack carry draws the pack at (#257): 0 none, 1 left, 2 right, as the pose byte sends it.
            .Num("packHand", driver.Pose.PackHand);
    }

    void Extra(string key, Vector3 v) =>
        cpExtra[key] = "[" + F(v.x) + "," + F(v.y) + "," + F(v.z) + "]";

    void Extra(string key, string text) =>
        cpExtra[key] = new JsonLine().Str("s", text).ToString()[5..^1];

    void Extra(string key, bool value) => cpExtra[key] = value ? "true" : "false";

    static string F(float f) => f.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Write <c>a-done.json</c> (the observer's stop signal) with the send counts, then the usual log and quit.</summary>
    void MpFinish(string reason)
    {
        if (finished)
            return;
        var sent = new StringBuilder("{");
        foreach (var kv in MpSendProbe.Sent)
            sent.Append(sent.Length > 1 ? "," : "")
                .Append('"')
                .Append(kv.Key)
                .Append("\":")
                .Append(kv.Value);
        ReportDegraded();
        var done = new JsonLine()
            .Num("t", Unix)
            .Str("reason", reason)
            .Num("pass", report.Passed)
            .Num("fail", report.Failed)
            .Num("skip", report.Skipped)
            .Bool("vr", VRSession.Active)
            .Num("sent151", MpSendProbe.Sent.TryGetValue(151, out int n) ? n : 0)
            .Num("sentRide", NetPoseSync.RideSent)
            .Raw("sent", sent.Append('}').ToString());
        try
        {
            File.WriteAllText(Path.Combine(MpDirectory, "a-done.json"), done + "\n");
        }
        catch (IOException e)
        {
            Plugin.Log.LogError("[mptest] cannot write a-done.json: " + e.Message);
        }
        Plugin.Log.LogInfo("[mptest] " + reason);
        Finish();
    }

    // ---------------------------------------------------------------- steps

    /// <summary>
    /// Join by id the way the game does: <c>SteamLobbyHandler.TryJoinLobby</c> (SteamLobbyHandler.cs:374) requests the
    /// lobby data, compares <c>PeakVersion</c> (:306, :332-349, mismatch modal otherwise), joins (:357, :107), asks the
    /// host for the Photon room over lobby chat (:169, :246, :279-281), and NetworkConnector joins it
    /// (NetworkConnector.cs:158-170). Then it checks the version, the lobby and that the master is the host.
    /// </summary>
    IEnumerator MpJoin()
    {
        var path = Path.Combine(MpDirectory, "lobby.json");
        string line = null;
        ulong lobbyId = 0;
        float end = Now + 240f;
        while (
            (line = ReadText(path)) == null
            || !JsonLine.TryReadNumber(line, "time", out var t)
            || Unix - t > 30 * 60
            || !ulong.TryParse(
                JsonLine.ReadString(line, "lobbyId"),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out lobbyId
            )
        )
        {
            if (Now > end)
            {
                Fail("no fresh lobby.json in " + MpDirectory);
                yield break;
            }
            yield return Wait(1f);
        }
        var host = JsonLine.ReadString(line, "hostSteamId");
        // The host drops lobby chat from its own account (SteamLobbyHandler.cs:222-225), so the room ID would never come.
        if (SteamUser.GetSteamID().m_SteamID.ToString(CultureInfo.InvariantCulture) == host)
        {
            Fail(
                $"this client and the host share Steam account {host}; restart this side's Steam client"
            );
            yield break;
        }
        var lobby = new CSteamID(lobbyId);
        var lobbies = GameHandler.GetService<SteamLobbyHandler>();
        lobbies.TryJoinLobby(lobby);
        yield return Until(
            () => InScene("Airport") && MpReady && Host() != null,
            240f,
            "not in the host's Airport room"
        );

        var theirs = SteamMatchmaking.GetLobbyData(lobby, "PeakVersion");
        var ours = new BuildVersion(Application.version).ToMatchmaking();
        bool inLobby = lobbies.InSteamLobby(out var current) && current == lobby;
        var master = PhotonNetwork.MasterClient?.UserId;
        Extra("lobbyId", lobbyId.ToString(CultureInfo.InvariantCulture));
        Extra("lobbyVersion", theirs);
        Extra("localVersion", ours);
        Extra("versionOk", !string.IsNullOrEmpty(theirs) && theirs == ours);
        Extra("inLobby", inLobby);
        Extra("masterIsHost", master != null && master == host);
        Extra("room", PhotonNetwork.CurrentRoom?.Name);
        cpExtra["players"] = (PhotonNetwork.CurrentRoom?.PlayerCount ?? 0).ToString(
            CultureInfo.InvariantCulture
        );
        if (!stepOk)
            yield break;
        var note =
            $"lobby {lobbyId}, version {theirs} vs ours {ours}, in lobby {inLobby}, master {master} host {host}";
        if (theirs != ours)
            Fail("version mismatch: " + note);
        else if (!inLobby)
            Fail("not in the Steam lobby: " + note);
        else if (master != host)
            Fail("the master is not the host: " + note);
        else
            stepNote = note;
        yield return Wait(3f);
    }

    /// <summary>
    /// <c>-mprole a-host</c>: A hosts from the title, as the observer does when it hosts (Observer.cs
    /// <c>HostLobby</c>), and the step keeps the join's checkpoint name and fields. The lobby type is set to Friends for
    /// the hosting, so B can join by id (the default InviteOnly is a Private lobby, LobbyTypeSetting.cs:34,
    /// SteamLobbyAPI.cs:78-81), and put back when the step ends. The title's Host button (MainMenuMainPage.cs:47,
    /// :231) -> StartMultiplayerLobby (:253) -> NetCode.Matchmaking.CreateLobby (:331-334) loads the Airport, and
    /// NetworkConnector creates the Photon room (NetworkConnector.cs:146-156). Then A writes <c>lobby.json</c> for B
    /// (a temp file, then a move), checks that it is the master and waits for B in the room. A, as master, later loads
    /// the island itself (<see cref="Board"/>), and spawns its own items (<see cref="MpSpawnItem"/>).
    /// </summary>
    IEnumerator MpHost()
    {
        var pages = FindAnyObjectByType<MainMenuPageHandler>();
        if (pages != null && pages.currentPage is not MainMenuMainPage)
            pages.TransistionToPage<MainMenuMainPage>();
        MainMenuMainPage page = null;
        yield return Until(
            () =>
                (page = FindAnyObjectByType<MainMenuMainPage>()) != null
                && page.isActiveAndEnabled
                && !LoadingScreenHandler.loading,
            30f,
            "no title page with its Host button"
        );
        if (!stepOk)
            yield break;
        var settings = GameHandler.Instance.SettingsHandler;
        var lobbyType = settings.GetSetting<LobbyTypeSetting>();
        var was = lobbyType.Value;
        if (was != LobbyTypeSetting.LobbyType.Friends)
        {
            lobbyType.SetValue(LobbyTypeSetting.LobbyType.Friends, settings, false);
            bodyRestore = () => lobbyType.SetValue(was, settings, false);
        }
        page.PlayButton.onClick.Invoke();
        // A game the mod check calls modded asks first (MainMenuMainPage.CheckModding, :296-316): Continue is its
        // first button (ModalButtonsField.Confiqure).
        yield return WaitFor(() => LoadingScreenHandler.loading || Zorro.UI.Modal.Modal.IsOpen, 5f);
        if (Zorro.UI.Modal.Modal.IsOpen && !LoadingScreenHandler.loading)
        {
            var body = Zorro.UI.Modal.Modal.Instance.bodyParent;
            var go =
                body != null ? body.GetComponentInChildren<UnityEngine.UI.Button>(false) : null;
            if (go == null)
            {
                Fail("hosting opened a modal with no button to continue");
                yield break;
            }
            Plugin.Log.LogInfo(
                "[mptest] hosting: the modded-game modal answered with its first button"
            );
            go.onClick.Invoke();
        }
        var lobbies = GameHandler.GetService<SteamLobbyHandler>();
        CSteamID lobby = default;
        yield return Until(
            () => InScene("Airport") && MpReady && lobbies.InSteamLobby(out lobby),
            240f,
            "hosted room not ready"
        );
        if (!stepOk)
            yield break;
        yield return Wait(2f);
        var lobbyJson = new JsonLine()
            .Str("lobbyId", lobby.m_SteamID.ToString(CultureInfo.InvariantCulture))
            .Str(
                "hostSteamId",
                SteamUser.GetSteamID().m_SteamID.ToString(CultureInfo.InvariantCulture)
            )
            .Num("time", Unix)
            .Str("room", PhotonNetwork.CurrentRoom?.Name)
            .Str("peakVersion", SteamMatchmaking.GetLobbyData(lobby, "PeakVersion"))
            .Str("game", Application.version)
            .ToString();
        var path = Path.Combine(MpDirectory, "lobby.json");
        try
        {
            File.WriteAllText(path + ".tmp", lobbyJson + "\n");
            if (File.Exists(path))
                File.Replace(path + ".tmp", path, null);
            else
                File.Move(path + ".tmp", path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Fail("cannot write lobby.json: " + e.Message);
            yield break;
        }
        var lobbyId = lobby.m_SteamID.ToString(CultureInfo.InvariantCulture);
        Plugin.Log.LogInfo($"[mptest] hosting lobby {lobbyId}; waiting for B");
        yield return Until(() => MpReady && Host() != null, 240f, "B did not join A's room");
        if (!stepOk)
            yield break;

        var theirs = SteamMatchmaking.GetLobbyData(lobby, "PeakVersion");
        var ours = new BuildVersion(Application.version).ToMatchmaking();
        bool inLobby = lobbies.InSteamLobby(out var current) && current == lobby;
        bool master = PhotonNetwork.IsMasterClient;
        Extra("lobbyId", lobbyId);
        Extra("lobbyVersion", theirs);
        Extra("localVersion", ours);
        Extra("versionOk", !string.IsNullOrEmpty(theirs) && theirs == ours);
        Extra("inLobby", inLobby);
        Extra("masterIsHost", master);
        Extra("role", MpRole.AHost);
        Extra("room", PhotonNetwork.CurrentRoom?.Name);
        cpExtra["players"] = (PhotonNetwork.CurrentRoom?.PlayerCount ?? 0).ToString(
            CultureInfo.InvariantCulture
        );
        var note =
            $"A hosts lobby {lobbyId}, version {theirs} vs ours {ours}, in lobby {inLobby}, master {master}";
        if (theirs != ours)
            Fail("version mismatch: " + note);
        else if (!inLobby)
            Fail("not in the Steam lobby: " + note);
        else if (!master)
            Fail("A hosts but is not the master client: " + note);
        else
            stepNote = note;
        yield return Wait(3f);
    }

    /// <summary>A step that does not apply to this run: SKIP with <paramref name="why"/>.</summary>
    IEnumerator MpSkip(string why)
    {
        stepSkip = why;
        yield break;
    }

    /// <summary>
    /// Under <c>-mprole a-host</c> A is the master and spawns what B spawns when it hosts (Observer.cs
    /// <c>SpawnItem</c>): the named item 0.7 m from A along <paramref name="dir"/>, 0.15 m over the ground there, by
    /// <c>PhotonNetwork.InstantiateItemRoom</c> as the game's spawners do (BerryBush.cs:31), held still until picked up
    /// (<c>Item.SetKinematicNetworked</c>, Item.cs:1179). B could not: <c>InstantiateItemRoom</c> is the master's.
    /// </summary>
    static bool MpSpawnItem(string prefabName, Vector3 dir, out string note)
    {
        var c = Character.localCharacter;
        Item prefab = null;
        foreach (var item in SingletonAsset<ItemDatabase>.Instance.Objects)
        {
            if (item != null && item.gameObject.name == prefabName)
            {
                prefab = item;
                break;
            }
        }
        if (c == null || prefab == null)
        {
            note = c == null ? "no local character" : "no " + prefabName + " in the item database";
            return false;
        }
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-4f)
            dir = c.data.lookDirection_Flat;
        var at = c.Center + dir.normalized * 0.7f;
        if (Terrain(at + Vector3.up, Vector3.down, 4f, out var hit))
            at = hit.point + Vector3.up * 0.15f;
        var go = PhotonNetwork.InstantiateItemRoom(prefab.gameObject.name, at, Quaternion.identity);
        if (go == null)
        {
            note = "spawning " + prefabName + " failed";
            return false;
        }
        go.GetComponent<Item>().SetKinematicNetworked(true, at, Quaternion.identity);
        note = "A hosts: spawned " + prefabName;
        return true;
    }

    /// <summary>
    /// Under <c>-mprole a-host</c>: a backpack on the ground 0.6 m from <paramref name="host"/> on the side away from A (in
    /// front of them it could spawn inside A, who had just put them down, and be thrown out of B's reach, b62), spawned by the
    /// master as the game's spawners do (<c>PhotonNetwork.InstantiateItemRoom</c>, BerryBush.cs:31), for B to wear.
    /// </summary>
    static bool MpSpawnPackBy(Character host, out string note)
    {
        Backpack prefab = null;
        foreach (var item in SingletonAsset<ItemDatabase>.Instance.Objects)
        {
            if (item is Backpack b && b.backpackType == BackpackSlot.BackpackType.Backpack)
            {
                prefab = b;
                break;
            }
        }
        if (prefab == null)
        {
            note = "no backpack in the item database";
            return false;
        }
        var go = PhotonNetwork.InstantiateItemRoom(
            prefab.gameObject.name,
            host.Center + Flat(host.Center - Character.localCharacter.Center) * 0.6f,
            Quaternion.identity
        );
        note = go != null ? "" : "spawning " + prefab.name + " beside the host failed";
        return go != null;
    }

    /// <summary>
    /// Button ping (Interact/Ping/PingInput.cs): the layout's ping hand (off-hand B/Y) aims its aim pose at the ground
    /// in front of the host and taps the button.
    /// </summary>
    IEnumerator PingStep()
    {
        var c = Character.localCharacter;
        var host = Host();
        if (!PingButtonHand(out bool left))
            yield break;
        var aim = PingSpotInHostsView(c, host);
        MpPingProbe.Last = null;
        PingProbe.Last = null;
        yield return ButtonAim(left, aim, 0.4f);
        yield return ButtonTap(left, aim);
        Script(left).SecondaryTouch = false;
        yield return WaitFor(() => MpPingProbe.Last != null, 2f);
        if (MpPingProbe.Last is not { } point)
        {
            Fail("no ping received");
            yield break;
        }
        Extra("ping", point);
        yield return WaitFor(() => PingProbe.Last != null, 1f);
        stepNote =
            $"ping {Vector3.Distance(point, aim):0.00} m from the aim point; own {PingProbe.Last?.Line ?? "probe wrote nothing"}";
    }

    /// <summary>How far (m) ahead of the host <see cref="PingSpotInHostsView"/> aims, and how far (degrees) off the
    /// host's view: well inside a flat camera's field, on ground it sees.</summary>
    const float PingSpotAhead = 3f;

    const float PingSpotOff = 25f;

    /// <summary>
    /// Ground in the host's view, on the side away from A. The old spot, 1.5 m from the host toward A, lay behind A's
    /// body from the host's camera, so the host's screenshot could say nothing about the marker (#130).
    /// </summary>
    static Vector3 PingSpotInHostsView(Character c, Character host)
    {
        var look = Flat(host.data.lookDirection_Flat);
        var toA = Flat(c.Center - host.Center);
        float side = Vector3.Dot(Vector3.Cross(Vector3.up, look), toA) > 0f ? -1f : 1f;
        if (
            OpenSpot(
                host.Center,
                look,
                new[] { side * PingSpotOff, side * 45f, side * 60f, -side * PingSpotOff },
                c,
                host,
                out var spot
            )
        )
            return spot;
        return host.Center + Quaternion.Euler(0f, side * PingSpotOff, 0f) * look * PingSpotAhead;
    }

    /// <summary>Ground <see cref="PingSpotAhead"/> m from <paramref name="from"/>, at the first of
    /// <paramref name="turns"/> (degrees off <paramref name="dir"/>) that is under open sky or a high roof and in plain
    /// view of both players' heads: a marker someone cannot see tells nothing.</summary>
    static bool OpenSpot(
        Vector3 from,
        Vector3 dir,
        float[] turns,
        Character c,
        Character host,
        out Vector3 spot
    )
    {
        foreach (float turn in turns)
        {
            var at = from + Quaternion.Euler(0f, turn, 0f) * dir * PingSpotAhead;
            if (!Terrain(at + Vector3.up * 2f, Vector3.down, 6f, out var ground))
                continue;
            var over = ground.point + Vector3.up * 0.15f;
            if (
                ground.normal.y < 0.7f
                || Physics.Linecast(
                    c.Head,
                    over,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
                || Physics.Linecast(
                    host.Head,
                    over,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
                continue;
            spot = ground.point;
            return true;
        }
        spot = default;
        return false;
    }

    /// <summary>
    /// ping-seen (#130): the host pings ground ahead of A through its own PointPinger (<see cref="MpRequest.Ping"/>) while
    /// A looks at it. <see cref="PingProbe"/> must report a marker from the host on this client: the distance check
    /// passed, its renderer on, its layer in the camera's mask and <c>renderer.isVisible</c>. A reads none of the
    /// marker's looks; its checkpoint's screenshot falls inside the marker's 2 s for those.
    /// </summary>
    IEnumerator PingSeen()
    {
        var c = Character.localCharacter;
        var host = Host();
        // Turned off the line to the host, so the spot is clear of the host's body from both cameras.
        if (
            !OpenSpot(
                c.Center,
                Flat(c.Center - host.Center),
                new[] { 60f, -60f, 100f, -100f, 140f, -140f },
                c,
                host,
                out var spot
            )
        )
        {
            SetupSkip("no open ground 3 m out in view of both players for the host to ping");
            yield break;
        }
        Face(spot);
        LookAtPoint(spot);
        yield return Wait(0.5f);
        PingProbe.Last = null;
        yield return Ask(MpRequest.Ping, from: spot, refusalSkips: true);
        if (AskFailed)
        {
            EndGlance();
            yield break;
        }
        yield return WaitFor(() => PingProbe.Last is { Local: false }, 2f);
        EndGlance();
        if (PingProbe.Last is not { Local: false } seen)
        {
            Fail("no ping from the host reached this client within 2 s");
            yield break;
        }
        Extra("pingSeen", seen.Marker && seen.Visible);
        if (!seen.Expected)
            Fail("the game's own distance check drops this ping: " + seen.Line);
        else if (!seen.Marker)
            Fail("no marker for the host's ping: " + seen.Line);
        else if (!seen.RendererOn || !seen.LayerSeen)
            Fail("the host's marker cannot draw: " + seen.Line);
        else if (!seen.Visible || !seen.InView)
            Fail("the host's marker is not visible: " + seen.Line);
        else
            stepNote = seen.Line;
    }

    /// <summary>Turns the hand so its aim pose (<c>VRRig.Aim</c>, the ping ray's origin) looks at a world point.</summary>
    void AimHand(VRRig rig, bool left, Vector3 world)
    {
        var hand = rig.Hand(left);
        var aim = rig.Aim(left);
        if (hand == null || aim == null)
            return;
        var offset = Quaternion.Inverse(hand.rotation) * aim.rotation;
        var want =
            Quaternion.LookRotation(world - aim.position, Vector3.up) * Quaternion.Inverse(offset);
        Script(left).Rotation = Quaternion.Inverse(rig.Origin.rotation) * want;
    }

    /// <summary>
    /// The kiosk any player may open, as a VR player boards: walk up, grip while looking at it (the grip's interact
    /// holds the kiosk's cast, AirportCheckInKiosk.cs:94-112, which opens the boarding pass), then the card goes onto
    /// the kiosk's card pad or, with the pass docked, the laser presses its Start (both BoardingPass.StartGame, :111,
    /// :228), and AirportCheckInKiosk.StartGame (:117-122) asks
    /// the master to load the island (:135-152): the vanilla host by default, A itself under <c>-mprole a-host</c>,
    /// where the RPC to the master runs here and A loads the island for both. Without VR, or when the hand path does not
    /// start the load, StartGame is called directly and the note names that shortcut. A flat A still passes; a VR A
    /// records a could-not-set-up SKIP, since the hand path went untested (#96), and the island still loads for the
    /// steps after it.
    /// </summary>
    IEnumerator Board()
    {
        var kiosk = FindAnyObjectByType<AirportCheckInKiosk>();
        if (kiosk == null)
        {
            Fail("no AirportCheckInKiosk");
            yield break;
        }
        string shortcut = "no VR";
        string untested = null;
        string handMiss = null;
        if (VRSession.Active)
        {
            // Inside the game's 2 m interact reach (Interaction.cs:7).
            yield return MpWalkPlanned(() => kiosk.transform.position, 1.6f, 15f, 6);
            yield return Sampled(BoardByHand(kiosk, s => handMiss = s), StoopWithCard);
            if (handMiss == null && headDrop > KioskStoopMost)
                handMiss = F(
                    $"the card only reached the kiosk with the head {headDrop:0.00} m down, past a bend to a counter ({KioskStoopMost:0.00} m)"
                );
            // A card that went in before the miss was noted may already be loading on its round trip to the host
            // (b51: the card started the game, then the reach check failed, and a second StartGame followed).
            if (handMiss != null)
            {
                shortcut = handMiss;
                yield return WaitFor(() => LoadingScreenHandler.loading, 3f);
                // In VR the step stands for the hand path, so any miss leaves it untested (#96): a SKIP once the
                // island is up, also when a load already started (under a-host the start is local and immediate).
                untested = "hand path: " + handMiss;
            }
        }
        if (!LoadingScreenHandler.loading)
        {
            // The island load is asked for directly; the note says which part of the hand path failed.
            string why = "shortcut: StartGame called directly, " + shortcut;
            if (VRSession.Active)
                untested = why;
            else
                Note(why);
            kiosk.StartGame(0);
        }
        yield return Until(() => LoadingScreenHandler.loading, 30f, "level load did not start");
        if (!stepOk)
            yield break;
        yield return Until(
            () => !InScene("Airport") && Singleton<MapHandler>.Instance != null && MpReady,
            300f,
            "level not ready"
        );
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        yield return Wait(5f);
        yield return Until(
            () => c.data.fallSeconds <= 0f && !c.data.passedOut && c.data.isGrounded,
            40f,
            "still down after the beach wake-up"
        );
        yield return Wait(2f);
        string scene = "on " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (untested != null)
            SetupSkip(scene + "; " + untested + (stepNote != null ? "; " + stepNote : ""));
        else
            stepNote = stepNote != null ? scene + "; " + stepNote : scene;
    }

    /// <summary>The player's path through the kiosk (see <see cref="Board"/>): the free hand's grip opens the pass, then
    /// the card in a hand goes onto the kiosk's card pad (#275), or with the pass docked the laser presses Start.
    /// <paramref name="failed"/> gets why when the load did not start.</summary>
    IEnumerator BoardByHand(AirportCheckInKiosk kiosk, Action<string> failed)
    {
        var pass = GUIManager.instance != null ? GUIManager.instance.boardingPass : null;
        if (pass == null)
        {
            failed("no boarding pass");
            yield break;
        }
        // The airport hands A its passport: the other hand grips.
        bool left = HeldItem() != null && !LocalHold.ItemInLeftHand;
        // On foot to a clear spot at the kiosk (the solo ToKiosk's stand-off, walked instead of warped), then the hand
        // on the kiosk's near face at chest height (MP run 14: the grip closed at rest 5.1 m away and missed it).
        string why = null;
        yield return ParkHolder();
        yield return MpToKioskFace(kiosk, left, s => why = s);
        if (why != null)
        {
            failed(why);
            yield break;
        }
        float cast = GameTiming.InteractSeconds(kiosk, Character.localCharacter);
        // A second grip after a miss, the hand put back on the face, as a player tries again; the note says what the
        // grip decided and what the game held (MP run 13: the grip at 1.0 m opened nothing and said nothing why).
        string gripNote = null;
        for (int attempt = 0; attempt < 2 && !pass.isOpen; attempt++)
        {
            if (attempt > 0)
            {
                yield return MpToKioskFace(kiosk, left, s => why = s);
                if (why != null)
                    break;
            }
            yield return GripTo(left, 1f, 0.1f);
            yield return Wait(0.2f);
            var interaction = Interaction.instance;
            var hovered = interaction != null ? interaction.currentHovered : null;
            bool held =
                interaction != null && interaction.currentHeldInteractible is AirportCheckInKiosk;
            gripNote = F(
                $"{PeakXR.Interact.PhysicalInteraction.LastGripNote}; hovered {(hovered != null ? hovered.GetName() : "nothing")}, kiosk held {held}"
            );
            yield return WaitFor(() => pass.isOpen, GameTiming.Budget(cast, 1f));
            yield return GripTo(left, 0f, 0.1f);
        }
        if (!pass.isOpen)
        {
            failed(
                F(
                    $"the grip did not open the boarding pass ({Vector3.Distance(Character.localCharacter.Center, kiosk.Center()):0.0} m from the kiosk; {why ?? gripNote})"
                )
            );
            yield break;
        }
        // BoardingPass.OnOpen fades it in over 0.5 s (BoardingPass.cs:147).
        yield return Wait(0.8f);
        // The solo vr.653 stubs the kiosk's StartGame (SelfTestStartGamePatch): a call there is the start.
        int callsBefore = SelfTestStartGamePatch.Calls;
        bool Started() =>
            LoadingScreenHandler.loading
            || (SelfTestStartGamePatch.Stub && SelfTestStartGamePatch.Calls > callsBefore);
        // #275: with the pass a card in a hand, the card goes onto the kiosk's card pad, a real start into the host.
        var card = PeakXR.UI.Lobby.PassCard.Instance;
        if (card != null && card.Hand >= 0)
        {
            bool cardLeft = card.Hand == 0;
            yield return ArmCard(cardLeft);
            if (cardMiss == null)
                yield return InsertCard(cardLeft);
            // ArmCard looked at the slot; the MP steps after this one keep their own look.
            EndGlance();
            if (cardMiss != null)
            {
                failed("the boarding card did not reach the kiosk slot: " + cardMiss);
                yield break;
            }
            yield return WaitFor(Started, StartWait());
            if (!Started())
                failed(
                    F(
                        $"the boarding card on the kiosk slot did not start the load (inserts {card.Inserts}, refusals {card.Refusals}, {card.NearestDistance:0.00} m from the {(card.SlotValid ? "counter pad" : "top-centre fallback")})"
                    )
                );
            else
                Note("boarded by card: grip opened the pass, the card went into the kiosk slot");
            yield break;
        }
        yield return LaserPress(pass.startGameButton);
        yield return WaitFor(Started, StartWait());
        if (!Started())
            failed("the laser press on Start did not start the load");
        else
            Note("boarded by hand: grip opened the pass, laser pressed Start");
    }

    /// <summary>How long (s) the kiosk's start may take to show: a guest's StartGame goes to the host and the load
    /// begins when the host's BeginIslandLoadRPC comes back (AirportCheckInKiosk.cs:117-147), 4.5 s at 12 fps in
    /// MP round c2u (B hosting), so a guest waits <see cref="KioskGuestStart"/>; the host starts at once.</summary>
    static float StartWait() => PhotonNetwork.IsMasterClient ? 3f : KioskGuestStart;

    const float KioskGuestStart = 10f;

    /// <summary>
    /// Walks to the nearest clear spot around the kiosk at the solo steps' stand-off (<see cref="KioskStandOff"/>
    /// past its bounds on eight headings, the floor found down from the kiosk's top so never the roof), steps in until
    /// the near face at chest height is 0.5 m ahead, and puts the <paramref name="left"/> hand on it. Each walk is
    /// bounded; <paramref name="failed"/> gets why when no spot or face is reached.
    /// </summary>
    IEnumerator MpToKioskFace(AirportCheckInKiosk kiosk, bool left, Action<string> failed)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        PeakXR.UI.Lobby.KioskDock.Measure(kiosk.transform, out var centre, out var top);
        var bounds = KioskBounds(kiosk);
        var forward = Flat(kiosk.transform.forward);
        var spots = new List<Vector3>();
        for (int i = 0; i < 8; i++)
        {
            var dir = Quaternion.Euler(0f, i * 45f, 0f) * forward;
            float reach =
                Mathf.Abs(dir.x) * bounds.extents.x
                + Mathf.Abs(dir.z) * bounds.extents.z
                + KioskStandOff;
            var spot = new Vector3(bounds.center.x, top, bounds.center.z) + dir * reach;
            if (Terrain(spot, Vector3.down, top - bounds.min.y + 1f, out var floor))
                spots.Add(floor.point);
        }
        // Front first, then round from it, as the solo ToKiosk tries them: the card pad lies toward the kiosk's front, and
        // from its back the card hand needed 1.05-1.07 m from the eye, past a player's reach (#96: b48, b50, b51,
        // always the back, the spot nearest a walk from the spawn).
        bool there = false;
        var walkFrom = c.Center;
        var lastSpot = bounds.center;
        for (int i = 0; i < spots.Count && i < 3 && !there; i++)
        {
            var spot = spots[i];
            lastSpot = spot;
            yield return MpWalkPlanned(() => spot, 0.25f, 12f);
            there = FlatDistance(c.Center, spot) <= 0.45f;
        }
        if (!there)
        {
            failed(
                F(
                    $"no spot at the kiosk reached on foot ({FlatDistance(c.Center, bounds.center):0.0} m from it, stopped at {c.Center:F1}, {FlatDistance(c.Center, walkFrom):0.0} m from where this walk began, kiosk at {bounds.center:F1}; {WalkBlocker(c, lastSpot)})"
                )
            );
            yield break;
        }
        // In front of the card slot, not only of the kiosk: the walk stops on the body, and an eye 0.6 m to the slot's side
        // needed the card hand 1.028 m from it, past a player's reach (#96, b60).
        var slot = kiosk.transform.TransformPoint(BoardingCard.SlotLocal.U());
        var front = Flat(lastSpot - slot);
        Face(slot);
        yield return Wait(0.5f);
        // Out to KioskEyeOut both ways: an eye stopped closer, over the counter (0.27 m out in c3j and c3k), started the face
        // ray below inside the kiosk, and the step skipped.
        yield return MpEyeTo(() => slot + front * RealScale.World(KioskEyeOut));
        Face(centre);
        yield return Wait(0.5f);
        var eye = rig.Head.position;
        float y = Mathf.Min(eye.y - 0.35f, top - 0.1f, bounds.max.y - 0.1f);
        var from = new Vector3(eye.x, y, eye.z);
        // The face toward the slot: the step in below follows it, and toward the kiosk's middle it carried the eye 0.3 m
        // off the slot again, the card hand 1.01 m from it at world scale 1.10 (#96, b64). The middle when nothing of the
        // kiosk stands that way.
        bool KioskFace(Vector3 at, out RaycastHit hit)
        {
            var toward = new Vector3(at.x, y, at.z) - from;
            hit = default;
            return toward.sqrMagnitude >= 1e-4f
                && Physics.Raycast(
                    from,
                    toward.normalized,
                    out hit,
                    toward.magnitude + bounds.extents.magnitude,
                    HelperFunctions.AllPhysicalExceptCharacter,
                    QueryTriggerInteraction.Ignore
                )
                && hit.collider.GetComponentInParent<AirportCheckInKiosk>() == kiosk;
        }
        if (!KioskFace(slot, out var face) && !KioskFace(bounds.center, out face))
        {
            failed(
                F(
                    $"no kiosk face at hand height from the stand spot (eye {Vector3.Dot(eye - slot, front):0.00} m out from the card slot, wanted {RealScale.World(KioskEyeOut):0.00})"
                )
            );
            yield break;
        }
        var touch = face.point + face.normal * 0.02f;
        var gap = touch - eye;
        gap.y = 0f;
        if (gap.magnitude > 0.6f)
        {
            // Step in, as a player does when the top overhangs the face (the solo step's run 51 note).
            var to = c.Center + gap.normalized * (gap.magnitude - 0.5f);
            yield return MpWalkBounded(() => to, 0.15f, 3f);
            Face(centre);
            yield return Wait(0.3f);
        }
        yield return MoveTo(left, () => touch, 0.5f);
        if (OverReach(left) is { } far)
            failed(far);
    }

    /// <summary>How far (real m) out in front of the card slot A's eye may stand at the kiosk. The card hand ends 0.27 m
    /// beside the slot: at world scale 1.10 an eye 0.48-0.61 world m out needed a bend of 0.06 m at most, one 0.72-0.74
    /// out 0.39-0.43 m (#96, b64).</summary>
    const float KioskEyeOut = 0.55f;

    /// <summary>The hand with the passport down at its own side: held up at rest it stood in front of the kiosk's face,
    /// and the other hand's grip there joined the passport instead of opening the pass (#96, b60 r1: the second grip
    /// 0.26 m from the kiosk hand).</summary>
    IEnumerator ParkHolder() =>
        HeldItem() != null ? CarryFoodBack(LocalHold.ItemInLeftHand) : Wait(0f);

    /// <summary>What stands in the straight walk from A toward <paramref name="goal"/>, for a stalled walk's note (#96:
    /// A stopped at the same spawn spot in several runs, and the detour's capsule ignores characters): the first hit of
    /// a knee-to-chest capsule over 3 m on every layer, with the host's place.</summary>
    static string WalkBlocker(Character c, Vector3 goal)
    {
        var to = goal - c.Center;
        to.y = 0f;
        var host = Host();
        string hostNote = host != null ? F($"the host at {host.Center:F1}") : "no host";
        if (to.sqrMagnitude < 1e-4f)
            return hostNote;
        if (
            !Physics.CapsuleCast(
                c.Center + Vector3.up * 0.3f,
                c.Center + Vector3.down * 0.4f,
                0.25f,
                to.normalized,
                out var hit,
                3f,
                ~0,
                QueryTriggerInteraction.Ignore
            )
        )
            return "nothing within 3 m toward the spot, " + hostNote;
        var root = hit.collider.GetComponentInParent<Character>();
        return F(
            $"toward the spot {hit.distance:0.00} m: {hit.collider.name} on {LayerMask.LayerToName(hit.collider.gameObject.layer)}{(root != null ? $" (character {(root == c ? "A itself" : root == host ? "the host" : root.characterName)})" : "")}, {hostNote}"
        );
    }

    /// <summary>Lifts suitcase lids (<see cref="LiftLid"/>): always one, then more until enough food and other items lie
    /// around, trying at most six cases. The first does not wait for a shortage: the beach spawns enough items by
    /// itself, so no run opened a case and B never saw one open over the network (#332). A case the walk cannot reach
    /// (terrain, another case in the way) is passed over for the next; SKIP by name when none could be opened.
    /// The checkpoint's <c>openedAt</c> names where each opened case stands, so mp-check finds each one open on B
    /// however far apart they are.</summary>
    IEnumerator OpenLuggage()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var tried = new HashSet<Luggage>();
        var openedAt = new List<string>();
        int opened = 0;
        int unreached = 0;
        while (tried.Count < 6 && (opened == 0 || !EnoughItems()))
        {
            var lug = Nearest<Luggage>(
                c.Center,
                l => !l.IsOpen && l is not RespawnChest && !tried.Contains(l)
            );
            if (lug == null || (lug.Center() - c.Center).sqrMagnitude > LuggageFar * LuggageFar)
                break;
            tried.Add(lug);
            // The SP step stands 0.8 m from the centre; online the case's own collider can stop the body farther out
            // than that, so the reach is measured from its solid surface.
            var solid = SolidColliders(lug);
            var centre = lug.Center();
            yield return WalkTo(
                () => SolidPoint(solid, centre, Character.localCharacter.Center),
                0.5f,
                false
            );
            var near = SolidPoint(solid, centre, c.Center) - c.Center;
            near.y = 0f;
            if (near.magnitude > 0.6f)
            {
                unreached++;
                continue;
            }
            Face(lug.Center());
            yield return Wait(0.4f);
            yield return LiftLid(lug);
            if (!stepOk || stepSkip != null)
                yield break;
            opened++;
            var at = lug.transform.position;
            openedAt.Add("[" + F(at.x) + "," + F(at.y) + "," + F(at.z) + "]");
            cpExtra["openedAt"] = "[" + string.Join(",", openedAt) + "]";
            yield return Wait(2.5f);
            yield return MpRest();
        }
        int food = CountNear(true);
        int other = CountNear(false);
        var note =
            $"opened {opened} suitcase(s), {unreached} out of reach; {food} food and {other} other items within {NearItems:0} m";
        if (food + other == 0)
            Fail(note);
        else if (opened == 0)
            SetupSkip($"{note}; {tried.Count} closed case(s) within {LuggageFar:0} m tried");
        else
            stepNote = note;
    }

    /// <summary>The last report line for <paramref name="id"/> passed.</summary>
    bool StepPassed(string id)
    {
        for (int i = report.Steps.Count - 1; i >= 0; i--)
        {
            if (report.Steps[i].Id == id)
                return report.Steps[i].Passed && !report.Steps[i].Skipped;
        }
        return false;
    }

    IEnumerator GrabNearest(bool food)
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var item = NearestGround(i => IsFood(i) == food);
        bool fallback = item == null;
        if (fallback)
            item = NearestGround(_ => true);
        // Reached for again when it slid off under the hand, then the next one: on a slope a player does the same (#100).
        yield return GrabReachable(i => fallback || IsFood(i) == food, item, nextOnMiss: true);
        mpItem = HeldItem();
        if (fallback && mpItem != null)
            Note(
                $"{stepNote ?? "grabbed"}; no {(food ? "food" : "non-food")} item near, took {mpItem.name} instead"
            );
    }

    /// <summary>Drop through <c>Interaction.DropButton</c> (default DominantSecondary): a tap is the game's drop with no
    /// charge (CharacterItems.cs:252 DoDropping, :385 DropItemRpc).</summary>
    IEnumerator DropByButton()
    {
        var held = HeldItem();
        if (held == null)
        {
            Fail("nothing in hand");
            yield break;
        }
        ushort id = held.itemID;
        cpItemId = id;
        SnapshotItems();
        yield return TapDrop();
        yield return Until(() => HeldItem() == null, 2f, "the drop button did not drop it");
        if (!stepOk)
            yield break;
        Item dropped = null;
        yield return WaitFor(() => (dropped = NewItem(id)) != null, 2f);
        if (dropped == null)
        {
            Fail("no dropped item in the world");
            yield break;
        }
        yield return Settle(dropped);
        mpItem = dropped;
        if (dropped == null)
        {
            Fail("dropped item vanished");
            yield break;
        }
        Extra("landing", dropped.Center());
        stepNote = $"dropped {dropped.name}";
    }

    /// <summary>How many times <see cref="PickUpAgain"/> reaches for an item that moves off.</summary>
    const int MpPickupReaches = 3;

    /// <summary>Picks up the item the drop step left; another item would not test the pickup of a dropped one.</summary>
    IEnumerator PickUpAgain()
    {
        var item = OnGround(mpItem);
        if (item == null)
        {
            Fail("the dropped item is no longer on the ground to pick up");
            yield break;
        }
        // The kind, not the object: a pickup destroys the one on the ground and puts a new one in the hand.
        ushort id = item.itemID;
        bool InHand()
        {
            var held = HeldItem();
            return held != null && held.itemID == id;
        }
        yield return GrabWorld(item);
        // It rolls off under the reach, or the own leg kicks it (#100, vanilla B: a can 1.25 m down a 7 degree slope; b66:
        // bandages 7 m away): a player lets it come to rest, walks after it and reaches again.
        string first = failNote;
        int reaches = 1;
        for (; !stepOk && reaches < MpPickupReaches; reaches++)
        {
            stepOk = true;
            failNote = null;
            // A grip on air takes what the view aims at (#100).
            yield return MpDropHeld();
            yield return Settle(mpItem);
            if (OnGround(mpItem) is not { } rolled)
                break;
            yield return GrabReachable(i => i == rolled, rolled, tries: 1);
            if (stepOk && stepSkip == null && InHand())
            {
                stepNote = F($"reached {reaches + 1} times: the first reach said {first}");
                break;
            }
            if (stepOk)
                Fail(stepSkip ?? "the reach after it ended with nothing in hand");
            stepSkip = null;
        }
        if (!InHand() && stepOk)
            Fail(first ?? "the dropped item did not come to hand");
        mpItem = HeldItem();
    }

    /// <summary>Throws the held item (<see cref="ThrowHeld"/>) past the host: the first of <see cref="MpThrowAim"/>'s
    /// headings, 60 to 180 degrees off the line to them, that vr.13's clear-flight test passes. Thrown at a host 1.4 m
    /// away the item stopped on their body (#310). SKIP when no heading is clear.</summary>
    IEnumerator ThrowToHost()
    {
        var held = HeldItem();
        if (held == null)
        {
            Fail("nothing in hand");
            yield break;
        }
        cpItemId = held.itemID;
        var eye = VRRig.Instance.Head.position;
        var toHostLevel = Flat(HostCenter() - eye);
        bool left = LocalHold.ItemInLeftHand;
        float yaw = float.NaN;
        for (int i = 0; i < MpThrowAim.Count && float.IsNaN(yaw); i++)
        {
            float y = MpThrowAim.Heading(i, left);
            if (!ThrowHeadingClosed(eye, Quaternion.Euler(0f, y, 0f) * toHostLevel))
                yaw = y;
        }
        if (float.IsNaN(yaw))
        {
            SetupFailed(
                F(
                    $"no heading {MpThrowAim.Aside:0}-{MpThrowAim.Most:0}° beside the host is {ThrowClear:0} m clear"
                )
            );
            yield break;
        }
        var aim = Quaternion.Euler(0f, yaw, 0f) * toHostLevel;
        Face(eye + aim);
        Extra("aim", aim);
        yield return Wait(0.5f);
        var from = Character.localCharacter.Center;
        // From the eye, as the heading was picked: the turn swings the body about 0.3 m behind it, and at 1 m from the host
        // the same aim reads 15 degrees closer to them from there (b64, r1: 44 of 60).
        eye = VRRig.Instance.Head.position;
        Extra("throwEye", eye);
        var toHost = HelperFunctions.ZeroY(HostCenter() - eye);
        yield return ThrowHeld();
        if (lastLanding is { } landed)
        {
            Extra("landing", landed);
            var host = Host();
            if (host != null)
                cpExtra["landingToHost"] = F(Vector3.Distance(landed, host.Center));
            mpItem = NearestGround(i => i.itemID == cpItemId, landed);
            // The throw goes where the player faced: a release that dropped it at the feet or sent it off to the side
            // would land the same way on B (mp-check checks B's copy against A's landing).
            var flight = HelperFunctions.ZeroY(landed - from);
            float off = Vector3.Angle(flight, aim);
            float beside = Vector3.Angle(aim, toHost);
            if (!stepOk)
                yield break;
            if (flight.magnitude < MpThrowMinFlight || off > MpThrowMaxOff)
                Fail(
                    F(
                        $"landed {flight.magnitude:0.0} m out, {off:0}° off the aim {beside:0}° beside the host (want {MpThrowMinFlight:0} m or more within {MpThrowMaxOff:0}°)"
                    )
                );
            else
                Note(
                    F($"{stepNote ?? "thrown"}; {off:0}° off the aim, {beside:0}° beside the host")
                );
        }
    }

    /// <summary>A throw lands at least this far (m, flat) from where A stood: a drop at the feet is not a throw. MP run
    /// 13: 5.5 m.</summary>
    const float MpThrowMinFlight = 1.5f;

    /// <summary>How far (degrees) the landing may sit off the aimed heading (a hand arc and a bounce); b48 released
    /// 11° off the line it faced.</summary>
    const float MpThrowMaxOff = 35f;

    /// <summary>
    /// vr.249b-mp-button-throw (#30): a client's button throw flies along the holding hand's aim even while the look
    /// still turns. Before abe301d0 the client kept the charge and took the look force off along its own look, while
    /// the master added it back along its copy of the look, a package behind (CharacterItems.cs:391-395, :426). A
    /// static look cancels, so the step releases mid-flick: the look starts <see cref="FlickFrom"/> off the aim and
    /// turns toward it at <see cref="FlickRate"/>, and the throw goes on the frame it is <see cref="FlickRelease"/>
    /// off. The master's copy then sits farther off than the client's look, which bends the old flight toward the look
    /// (about 12 degrees at a 20 degree lag; a flick turning away from the aim stays under 8, MpThrowAimJudgeTests).
    /// The copy A sees is the master's, so <see cref="MpThrowAim.Judge"/> reads its first 0.25 s of flight.
    /// </summary>
    IEnumerator MpButtonThrowAim()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return GrabReachable(
            i => i != mpItem && i.name.StartsWith(MpPlainItem, StringComparison.Ordinal),
            null,
            NearItems,
            3,
            nextOnMiss: true,
            spawn: MpPlainItem
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var c = Character.localCharacter;
        var held = HeldItem();
        if (held == null)
        {
            Fail("staging: nothing in hand after the fetch");
            yield break;
        }
        // A sticky item keeps its charge by design, and a backpack is sent still (HandThrow.ChargeKept).
        if (held is Backpack || c.data.currentStickyItem != null)
        {
            Fail(
                "staging: " + held.name + " is a backpack or sticky, which keep a charge by design"
            );
            yield break;
        }
        cpItemId = held.itemID;
        var rig = VRRig.Instance;
        var eye = rig.Head.position;
        var toHostLevel = Flat(HostCenter() - eye);
        bool left = LocalHold.ItemInLeftHand;
        float yaw = float.NaN;
        for (int i = 0; i < MpThrowAim.Count && float.IsNaN(yaw); i++)
        {
            float y = MpThrowAim.Heading(i, left);
            if (!ThrowHeadingClosed(eye, Quaternion.Euler(0f, y, 0f) * toHostLevel))
                yaw = y;
        }
        if (float.IsNaN(yaw))
        {
            SetupFailed(
                F(
                    $"no heading {MpThrowAim.Aside:0}-{MpThrowAim.Most:0}° beside the host is {ThrowClear:0} m clear"
                )
            );
            yield break;
        }
        var aim = Quaternion.Euler(0f, yaw, 0f) * toHostLevel;
        Face(eye + aim);
        Extra("aim", aim);
        yield return Wait(0.5f);
        yield return GripTo(left, 1f, 0.1f);
        HeadFrame(out var head, out var forward, out var right);
        SetHand(
            left,
            head + forward * 0.3f + Vector3.down * 0.2f + right * (left ? -0.15f : 0.15f)
        );
        var target = rig.Head.position + aim * 10f + Vector3.up * 2f;
        AimHand(rig, left, target);
        // The look turns away on the side opposite the holding hand.
        float side = left ? 1f : -1f;
        var headAtNow = VRInput.HeadPosition;
        var level = LevelNow();
        ScriptHead(headAtNow, level * Quaternion.Euler(0f, side * FlickFrom, 0f));
        bool dropHand = VRInput.LeftHanded;
        try
        {
            for (float end = Now + 0.4f; Now < end; )
            {
                AimHand(rig, left, target);
                yield return null;
            }
            SnapshotItems();
            Script(dropHand).Secondary = true;
            for (float end = Now + 2.5f; Now < end && c.refs.items.throwChargeLevel < 0.6f; )
            {
                AimHand(rig, left, target);
                yield return null;
            }
            float charge = c.refs.items.throwChargeLevel;
            if (charge < 0.6f)
            {
                Fail(F($"staging: the throw charged only to {charge:0.00} in 2.5 s"));
                yield break;
            }
            // The flick, toward the aim, and the release on the frame the look is FlickRelease off it.
            float flickStart = Now;
            var firstLook = PeakXR.Interact.ThrowAimCue.LookDirection(c);
            var releaseLook = firstLook;
            float releaseRate = 0f;
            bool released = false;
            ushort heldId = held.itemID;
            string heldName = held.name; // the throw destroys `held` before the flight checks read it
            while (HeldItem() != null && Now < flickStart + 1f)
            {
                float t = Now - flickStart;
                float turn = Mathf.Max(FlickFrom - FlickRate * t, FlickFrom - FlickSweep);
                ScriptHead(headAtNow, level * Quaternion.Euler(0f, side * turn, 0f));
                AimHand(rig, left, target);
                var look = PeakXR.Interact.ThrowAimCue.LookDirection(c);
                releaseLook = look;
                // Over the flick so far: the look answers last frame's turn, so one frame's turn over this frame's time
                // read 194 to 597 deg/s of the same 300 (b62).
                if (t > 0.03f)
                    releaseRate =
                        Mathf.Abs(Vector3.SignedAngle(Flat(firstLook), Flat(look), Vector3.up)) / t;
                if (
                    !released
                    && (
                        MpThrowAim.FlatOff(look.N(), aim.N()) <= FlickRelease
                        || t >= FlickSweep / FlickRate
                    )
                )
                {
                    Script(dropHand).Secondary = false;
                    released = true;
                }
                yield return null;
            }
            Script(dropHand).Secondary = false;
            float lookOff = MpThrowAim.FlatOff(releaseLook.N(), aim.N());
            Extra("look", Flat(releaseLook));
            if (HeldItem() != null)
            {
                Fail(F($"staging: the button release threw nothing (charge {charge:0.00})"));
                yield break;
            }
            if (releaseRate < 200f || lookOff < 45f)
            {
                Fail(
                    F(
                        $"staging: at the release the look turned {releaseRate:0}°/s (want 200 or more) and stood {lookOff:0}° off the aim (want 45 or more)"
                    )
                );
                yield break;
            }
            // A's copy of the thrown item (the master's), from its first sighting to 0.25 s later.
            Item thrown = null;
            for (float end = Now + 1.5f; Now < end && (thrown = NewItem(heldId)) == null; )
                yield return null;
            if (thrown == null)
            {
                Fail("no thrown " + heldName + " in the world");
                yield break;
            }
            var seenAt = thrown.Center();
            for (float end = Now + 0.25f; Now < end && thrown != null; )
                yield return null;
            if (thrown == null)
            {
                Fail("the thrown " + heldName + " vanished in flight");
                yield break;
            }
            var flight = thrown.Center() - seenAt;
            float offAim = MpThrowAim.FlatOff(flight.N(), aim.N());
            float offLook = MpThrowAim.FlatOff(flight.N(), releaseLook.N());
            // For mp-check's own angles: where it came to rest says where it bounced (b62: 5 degrees off the aim in flight,
            // at rest 18 m out and 31 off).
            Extra("flight", flight);
            // Where it came to rest, for mp-check's own reading on B.
            float still = 0f;
            for (float end = Now + 5f; thrown != null && Now < end && still < 0.3f; )
            {
                float speed = thrown.rig != null ? thrown.rig.linearVelocity.magnitude : 0f;
                still = speed < 0.2f ? still + Time.unscaledDeltaTime : 0f;
                yield return null;
            }
            if (thrown != null)
                Extra("landing", thrown.Center());
            string note = F(
                $"charge {charge:0.00}, look {lookOff:0}° off the aim turning {releaseRate:0}°/s at the release; the first 0.25 s flew {LevelOf(flight):0.00} m, {offAim:0}° off the aim and {offLook:0}° off the look"
            );
            if (MpAHosts)
                note += "; A is the master: the look lag is zero, so this run cannot catch #30";
            if (LevelOf(flight) < 0.5f)
                Fail("staging: the copy flew under 0.5 m level in its first 0.25 s: " + note);
            else if (!MpThrowAim.Judge(flight.N(), aim.N(), releaseLook.N()))
                Fail(
                    "the button throw bent toward the turning look (want 8° or less off the aim, 45° or more off the look): "
                        + note
                );
            else
                Note(note);
        }
        finally
        {
            Script(dropHand).Secondary = false;
            ReleaseHead();
        }
    }

    /// <summary>vr.249b's look at the flick's start, degrees off the aim on the side away from the holding hand.</summary>
    const float FlickFrom = 90f;

    /// <summary>vr.249b's flick toward the aim (degrees per second), and how far it turns at most.</summary>
    const float FlickRate = 300f;

    const float FlickSweep = 45f;

    /// <summary>vr.249b releases on the frame the look is this far off the aim: 0.1 s into the flick, so a copy of
    /// the look a package or two behind sits 10-30 degrees farther off, and 13 degrees over the judge's 45 so a
    /// fixed throw's landing keeps a margin in mp-check.</summary>
    const float FlickRelease = 58f;

    IEnumerator Eat()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return FetchFood(IsFood);
        if (!stepOk || stepSkip != null)
            yield break;
        cpItemId = HeldItem().itemID;
        yield return EatHeld();
        // What B's copy must come to (SyncStatusesRPC), and the level it must have reached first.
        Extra("hunger", eatenHunger);
    }

    IEnumerator Holster()
    {
        if (HeldItem() == null)
            yield return GrabReachable(_ => true, OnGround(mpItem), nextOnMiss: true);
        if (!stepOk || stepSkip != null)
            yield break;
        if (HeldItem() == null)
        {
            Fail("nothing to holster");
            yield break;
        }
        yield return HolsterAndDraw();
    }

    /// <summary>vr.15's climb at the nearest steep face reached on foot; by a warp when the walks reach none. B has to see
    /// the climb, and in three of b60's and b62's nine rounds A stuck on the way to every wall it knew.</summary>
    IEnumerator MpClimb()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        // On foot, so only walls near the player, nearest first; a wall the walk cannot reach (MP run 11: stuck 1.9 m
        // short) gives way to the next. Each try is bounded so all of them fit the step's budget.
        var walls = MpWalls(c);
        var rig = VRRig.Instance;
        int walks = Mathf.Min(walls.Count, MpWallTries);
        int tried = 0;
        bool reached = false;
        var from = c.Center;
        // A wall where the game itself let go during the pull, from ClimbWall's fail note.
        string letGoNote = null;
        int passedOver = 0;
        // The walks, then the warps when none of them arrived.
        for (int i = 0; i < walks + Mathf.Min(walks, MpWallWarps); i++)
        {
            bool warp = i >= walks;
            if (i == walks && reached)
                break;
            var (face, stand, profile) = walls[warp ? i - walks : i];
            if (warp)
            {
                // Turned first, as at the lip (LedgeSpot): a turn after it moves the body off its spot.
                rig.RotateYaw(
                    Vector3.SignedAngle(Flat(rig.Head.forward), -Flat(face.normal), Vector3.up)
                );
                warpHome = from;
                yield return MpWarp(c, CentreOver(c, stand), "the wall");
                // Refused: A has not moved, so it walks back as after any step (BackToHost).
                if (!PhotonNetwork.IsMasterClient && AskFailed)
                    warpHome = null;
                if (!stepOk || stepSkip != null)
                    yield break;
            }
            else
                yield return MpWalkBounded(() => stand, 0.4f, MpWallWalkSeconds);
            // On its ground, not under a roof or a terrace the wall stands on.
            if (FlatDistance(stand, c.Center) > 0.6f || !SelfTestChecks.OnLip(c.Center.y - stand.y))
                continue;
            reached = true;
            tried++;
            WallProfile = profile;
            rig.RotateYaw(
                Vector3.SignedAngle(Flat(rig.Head.forward), -Flat(face.normal), Vector3.up)
            );
            yield return Wait(0.6f);
            climbLetGo = false;
            yield return ClimbWall(face);
            Script(VRInput.LeftHanded).Grip = 0f;
            yield return WaitFor(() => !c.data.isClimbing, 2f);
            yield return Wait(1f);
            // Down and still before the checkpoint: the body hung a second after the hand let go, dropped 1.1 m as the
            // checkpoint was written, and B's copy read 1.02 m lower (b66).
            yield return WaitFor(
                () => c.data.isGrounded && c.data.avarageVelocity.magnitude < 0.3f,
                4f
            );
            yield return Wait(0.5f);
            if (stepOk && warp)
                stepNote += F(
                    $"; reached by a warp, since none of the {walks} nearest wall(s) was reachable on foot"
                );
            if (stepOk && passedOver > 0)
                stepNote += F(
                    $"; passed over {passedOver} wall(s) the game let go of: {letGoNote}"
                );
            if (stepOk || !climbLetGo)
                yield break;
            passedOver++;
            // The game let go of this face during the pull (#60: SampleWall refuses a facet flatter than 50 degrees
            // while the stick moves, on a coarse palm mesh): a bad wall, and vanilla's rule. On to the next.
            letGoNote = failNote;
            failNote = null;
            stepOk = true;
            Plugin.Log.LogInfo(
                "[mptest] climb passes over a wall the game let go of: " + letGoNote
            );
        }
        if (letGoNote != null)
        {
            Fail(letGoNote + F($" (the last of {tried} wall(s) climbed)"));
            yield break;
        }
        SetupSkip(
            walls.Count == 0
                ? $"no wall steep enough to climb ({MinWallAngle:0} deg from up or more from the hold to 1 m above) with walkable ground in front within {MpWallRange:0} m; online no test wall can be placed"
                : $"none of the {walks} nearest climbable walls ({walls.Count} within {MpWallRange:0} m) was reachable on foot, nor by a warp"
        );
    }

    /// <summary>The last <see cref="ClimbWall"/> failed because the game ended the climb during the pull with stamina
    /// left and the body under control: the face, not the arm, ended it.</summary>
    bool climbLetGo;

    /// <summary>Walls the climb step tries, the farthest it looks (m), and how long each walk may take: 5 walks of up
    /// to 25 s, plus the settle (about 14 s) and the climb itself (about 20 s), fit the step's 255 s, and so do two
    /// warps and climbs when no walk arrived. MP run 18 found
    /// one wall within 40 m and skipped, once the climb kept to faces under 68 degrees. On the same level a start 60 m
    /// from the nearest found none, and a walk covers 100 m in its 25 s (#60).</summary>
    const int MpWallTries = 5;

    /// <summary>The nearest walls A is warped to when no walk arrived: a second in case the game lets go of the first.</summary>
    const int MpWallWarps = 2;

    const float MpWallRange = 100f;

    const float MpWallWalkSeconds = 25f;

    /// <summary>
    /// Climbable faces with walkable ground in front within <see cref="MpWallRange"/> of A, nearest first: <see cref="WallsFrom"/>'s best
    /// face that the whole pull can climb, from A and from rings of seeds 6, 15, 30, 45, 60 and 80 m around A, at A's height
    /// and on the ground, each standing spot at least 2 m from the others.
    /// </summary>
    /// <summary>Steepest the face may lean back over the climber along the pull (deg from up): past it is an overhang
    /// the arm pull cannot rise up (MP run 26: 77/72/72 then 113/107 degrees 0.5-1 m above the hold, the body sank).</summary>
    const float MaxPullAngle = 85f;

    /// <summary>
    /// The face stays climbable along the whole 1 m arm pull: at the hold and every 0.25 m above it, a level ray from
    /// in front meets terrain between <see cref="MinWallAngle"/> and <see cref="MaxPullAngle"/> from up, so no overhang
    /// waits within the pull.
    /// </summary>
    static bool PullClimbable(RaycastHit face)
    {
        var flat = Flat(face.normal);
        if (flat.sqrMagnitude < 1e-4f)
            return false;
        var from = face.point + flat * 0.6f;
        for (float up = 0f; up <= 1.001f; up += 0.25f)
        {
            if (!Terrain(from + Vector3.up * up, -flat, 1.6f, out var hit))
                return false;
            float a = Vector3.Angle(hit.normal, Vector3.up);
            if (a < MinWallAngle || a > MaxPullAngle)
                return false;
        }
        return true;
    }

    static List<(RaycastHit Face, Vector3 Stand, string Profile)> MpWalls(Character c)
    {
        var found = new List<(RaycastHit Face, Vector3 Stand, string Profile)>();
        var home = c.Center;
        void From(Vector3 seed)
        {
            float best = float.MaxValue;
            RaycastHit face = default;
            var stand = Vector3.zero;
            // Each face is asked: the nearest alone, with an overhang over it, would hide a good one behind it.
            WallsFrom(seed, home, 1.2f, ref best, ref face, ref stand, PullClimbable);
            if (best == float.MaxValue || Vector3.Distance(stand, home) > MpWallRange)
                return;
            foreach (var other in found)
            {
                if (Vector3.Distance(other.Stand, stand) < 2f)
                    return;
            }
            found.Add((face, stand, WallProfile));
        }
        From(home);
        foreach (float radius in new[] { 6f, 15f, 30f, 45f, 60f, 80f })
        {
            for (int o = 0; o < 8; o++)
            {
                var seed = home + Quaternion.Euler(0f, o * 45f, 0f) * Vector3.forward * radius;
                From(seed);
                // And from the ground there: the wall b62's r2 and r3 climbed stands 5 m over the beach 25 m away, level with
                // the highest ray from A's own height, and r1 and r4 did not find it.
                if (Terrain(seed + Vector3.up * 40f, Vector3.down, 80f, out var ground))
                    From(ground.point + Vector3.up * 0.5f);
            }
        }
        found.Sort(
            (a, b) => Vector3.Distance(a.Stand, home).CompareTo(Vector3.Distance(b.Stand, home))
        );
        return found;
    }

    /// <summary><see cref="WalkTo"/> (not must-arrive) cut off after <paramref name="seconds"/>, the stick released
    /// either way.</summary>
    IEnumerator MpWalkBounded(Func<Vector3> target, float stop, float seconds)
    {
        yield return Guard(WalkTo(target, stop, false), Now + seconds, _ => { });
        Script(!VRInput.LeftHanded).Stick = Vector2.zero;
        yield return Wait(0.3f);
    }

    /// <summary>
    /// <see cref="MpWalkBounded"/> that walks around what blocks the straight line, as a player steps around a
    /// stanchion, a bench or along a wall. When a try ends short, A walks 3 m along the clear heading nearest the
    /// goal's (<see cref="ClearHeading"/>), keeping to the side that last worked so it follows a wall instead of
    /// pacing in front of it, then tries again; at most <paramref name="detours"/> times, each walk bounded by
    /// <paramref name="seconds"/>. MP run 16 and 12: a 2.5 m sidestep that swapped sides every try, judged by one ray at
    /// chest height, left A boxed in at the airport spawn for 75 s and pacing a wall 12 m short of the kiosk.
    /// </summary>
    IEnumerator MpWalkAround(Func<Vector3> target, float stop, float seconds, int detours = 3)
    {
        var c = Character.localCharacter;
        float side = 1f;
        var shut = new List<Vector3>();
        for (int i = 0; ; i++)
        {
            yield return MpWalkBounded(target, stop, seconds);
            if (FlatDistance(c.Center, target()) <= stop + 0.2f || i >= detours)
                yield break;
            var to = target() - c.Center;
            to.y = 0f;
            if (to.sqrMagnitude < 1e-4f)
                yield break;
            if (ClearHeading(c, to.normalized, ref side, shut) is not { } dir)
                yield break;
            var from = c.Center;
            var aside = from + dir * MpDetourStep;
            yield return MpWalkBounded(() => aside, 0.4f, 4f);
            // The walk is the measure: a heading the cast called clear but the body could not walk is shut for the
            // rest of this walk (MP run 13: the same 30 degree heading, blocked 0.3 m out by something the cast did not
            // see, was tried six times and A stayed put for 220 s, 53 m from the kiosk).
            if (FlatDistance(c.Center, from) < 1f)
            {
                shut.Add(dir);
                side = -side;
            }
        }
    }

    /// <summary>How far one detour walks (m).</summary>
    const float MpDetourStep = 3f;

    /// <summary>
    /// The heading nearest <paramref name="goal"/> (flat, normalised) that a body can walk <see cref="MpDetourStep"/>
    /// along: a capsule from knee to chest height swept 30 to 150 degrees off the goal, <paramref name="side"/> first at
    /// each angle (+1 turns right), passing over a heading within 20 degrees of one in <paramref name="shut"/>. Sets
    /// <paramref name="side"/> to the side taken; null when every heading is shut.
    /// </summary>
    static Vector3? ClearHeading(Character c, Vector3 goal, ref float side, List<Vector3> shut)
    {
        var top = c.Center + Vector3.up * 0.3f;
        var bottom = c.Center + Vector3.down * 0.4f;
        for (int a = 30; a <= 150; a += 30)
        {
            for (int k = 0; k < 2; k++)
            {
                float s = k == 0 ? side : -side;
                var dir = Quaternion.Euler(0f, s * a, 0f) * goal;
                if (Shut(shut, dir))
                    continue;
                if (
                    !Physics.CapsuleCast(
                        top,
                        bottom,
                        0.25f,
                        dir,
                        MpDetourStep,
                        HelperFunctions.AllPhysicalExceptCharacter,
                        QueryTriggerInteraction.Ignore
                    )
                )
                {
                    side = s;
                    return dir;
                }
            }
        }
        return null;
    }

    static bool Shut(List<Vector3> shut, Vector3 dir)
    {
        foreach (var d in shut)
        {
            if (Vector3.Dot(d, dir) > 0.94f)
                return true;
        }
        return false;
    }

    IEnumerator MpTwoHand()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var info = new ItemHoldInfo();
        // The nearest reachable one, walking around what blocks the way and passing over one it cannot reach (MP run
        // 23: the walk to the nearest stopped 0.7 m short against a blocker and the step failed). Not a book: it takes a
        // second hand only at its offered edge or tray, never at the centre TwoHandHeld closes on (#311).
        yield return GrabReachable(
            i => info.Bind(i) && info.Profile.Handedness != Handedness.OneHand && !info.IsBook,
            spawn: MpTwoHandItem
        );
        if (!stepOk || stepSkip != null)
            yield break;
        yield return TwoHandHeld();
        if (!stepOk)
            yield break;
        // The step's last grip opening drops the item: the checkpoint waits for the free hands, as it does for a
        // holding hand, or it reads arms still on the way (#145: own bones 0.38 m off the tracked hands).
        yield return WaitFor(() => HeldItem() == null, 1f);
        yield return MpRest();
        yield return FreeHandsSettled();
        // MpRest's right hand ends just before the checkpoint, and B draws it a pose delay and an arm settle later
        // (#145: 0.25 m mid-rise at B's checkpoint, 0.03 m 0.66 s on).
        yield return Wait(PeerCopyLag);
    }

    /// <summary>
    /// Food held at the host's mouth with the trigger up: after the mouth dwell (<see cref="HandOver.MouthDwell"/>, issue
    /// #14) interact.social's feed (Social/SocialHands.cs UpdateFeed) holds use-secondary, the game's feed path runs (Item.SendFeedDataRPC, Item.cs:996; Character.FeedItem, Character.cs:1680 ->
    /// GetFedItemRPC :1686 on the host, who needs to do nothing).
    /// </summary>
    IEnumerator Feed()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return GrabReachable(
            i => IsFood(i) && i.canUseOnFriend,
            null,
            NearItems,
            3,
            spawn: MpFeedFood
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        string foodName = item.name;
        cpItemId = item.itemID;
        bool left = LocalHold.ItemInLeftHand;
        var c = Character.localCharacter;
        // The game's own mark of a finished feed on the feeder (Item.FinishCastSecondary, Item.cs:1043): a drop or a
        // lost grip also takes the item from the hand, and only this tells them apart.
        float consumedBefore = c.data.lastConsumedItem;
        // Carried low at the side and a little back on the walk in, as a player carries food they are not offering
        // (MP run 13, #93: held at chest height it passed the host's mouth during a stop between stick pulses; MP run
        // 14: 0.15 m ahead it still met the mouth of a host standing lower on the slope and fed them in a pause).
        yield return CarryFoodBack(left);
        // The walk's stop is on A's mass centre; its eye stands up to 0.28 m ahead of that (MP runs 18 and 19).
        yield return WalkTo(HostCenter, MpSqueezeEye + 0.3f, true);
        if (!stepOk)
            yield break;
        var host = Host();
        var rig = VRRig.Instance;
        yield return MpToHostFront(host);
        if (!stepOk || stepSkip != null)
            yield break;
        // The stand-off is measured from the eye, so the eye goes over the body first: left 0.48 m behind it, the first
        // step in brought the eye 0.65 m nearer, and the hold put the food's place 0.17 m from the mouth (c3r).
        yield return EyeOverBody();
        yield return MpStandOff(host);
        bool walkFed = c.data.lastConsumedItem != consumedBefore;
        if (item == null || HeldItem() != item)
        {
            Fail(
                walkFed
                    ? "the host was fed on the way in, before the squeeze beside the mouth"
                    : "the food left the hand on the walk in"
            );
            yield break;
        }
        // The squeeze starts with the game's use-on-friend released, so it tests the squeeze alone (MP run 14, #93: a
        // pause on the walk in fed the multi-use ScoutCookies, which stays in hand, and the band only read that).
        string walkNote = "";
        if (walkFed || item.isUsingSecondary || c.input.useSecondaryIsPressed)
        {
            walkNote = F(
                $"the walk in {(walkFed ? "fed the host" : "held use-on-friend")} (gap {Social.SocialHands.FeedGap(item, HostPart(host, BodypartType.Head)):0.00} m, hand-over feeding {Social.SocialHands.Instance.FeedReady}); "
            );
            yield return CarryFoodBack(left);
            yield return WaitFor(
                () => item == null || (!item.isUsingSecondary && !c.input.useSecondaryIsPressed),
                2f
            );
            if (item == null || HeldItem() != item || item.isUsingSecondary)
            {
                Fail(walkNote + "use-on-friend did not let go with the food held back");
                yield break;
            }
            consumedBefore = c.data.lastConsumedItem;
        }
        yield return GripTo(left, 1f, 0.1f);
        float best = float.MaxValue;
        float atMouth = 0f;
        // The item's place on the controller, taken once while it rests in the hand: reading it every frame from
        // the item fed the weld's lag back into the aim (MP run 25: the hand jumped 0.9 m as the weld let go and
        // rejoined, and the item left the mouth).
        var grip = HeldGrip.Of(rig, Script(left), item);
        yield return MoveTrack(left, LowAhead(left), 0.3f);
        // First a squeeze just short of the mouth, outside the feed zone: it must not feed and must say "closer"
        // (OutOfReach) with the ring on the host's mouth, never nothing (HandOver.Context). Only the hand moves, from
        // MpStandOff's stance: the bag's near end stays clear of A's own mouth, where a squeeze is an eat try and stays
        // quiet (HeldGestures.AwayFromMouth), and the hand clear of the host's face (MP run 12, #93).
        float bandMark = -1f;
        float placedFor = 0f;
        float bandEnd = Now + MpBandBudget;
        // The band is on the item's nearest point (the zone's measure, SocialHands.FeedGap), whatever its length. It
        // starts past the zone's exit radius, not its entry: an item that once came within FeedRadius stays in the zone
        // out to FeedExitRadius, and a squeeze there feeds (MP run 17, #111: the band's 0.26 m floor sat inside the 0.30 m
        // exit, and the host was fed). It ends inside NearFriendRadius, where the refusal says "closer". While the host's
        // body keeps the item it is on the nearer of the item and its place, as the near band reads it (HandOver.NearGap,
        // #112): their head kept the food 0.42-0.47 m off with its place 0.35-0.40 m, and the step failed (c1r, c3r2).
        const float bandLow = MpBandLow;
        const float bandHigh = MpBandHigh;
        var holdHand = PeakXR.Interact.Physical.ItemGestures.HoldingHand(rig);
        float ownGap = 0f;
        string pressNote = null;
        // The first frame the game's use-on-friend runs in the band: which path pressed it, and the gaps then.
        string useNote = null;
        float bandMin = float.MaxValue,
            bandMax = 0f;
        // The nearest the item came to the mouth before the squeeze, A's eye from the mouth, the steps in and how long
        // the hand has been out at its full hold and still short of the band.
        float approachMin = float.MaxValue;
        float bandEye = 0f;
        int bandSteps = 0;
        // Steps back count apart from steps in: three back on a host who stood higher used up the shared count, and A was
        // left 1.57 m from the mouth with no step in (dummy run, the item kept by their hip).
        int backSteps = 0;
        float shortFor = 0f;
        bool ringInBand = false;
        // The item's place on the controller from the mouth, its nearest, and how long it sat in the band with the item
        // itself kept farther off (#119).
        float placeMin = float.MaxValue;
        float offFor = 0f;
        float closeFor = 0f;
        string offNote = null;
        // The place and the host's keep as the squeeze began.
        string squeezeAt = "";
        var driver = AvatarPoseDriver.Of(c);
        void NoteUse(float gap)
        {
            if (
                useNote == null
                && item != null
                && (item.isUsingSecondary || c.input.useSecondaryIsPressed)
            )
                useNote = F(
                    $"use-on-friend on {(bandMark >= 0f ? "after" : "before")} the squeeze at gap {gap:0.00} m, hand-over feeding {Social.SocialHands.Instance.FeedReady}, hand-over owns the trigger {Social.SocialHands.Instance.HandOverOwnsTrigger}, trigger {VRInput.Hand(left).Trigger:0.00}"
                );
        }
        // A destroyed item is == null, and so is HeldItem() once it is gone: test the item first (MP run 17, #111).
        while (Now < bandEnd && item != null && HeldItem() == item && host != null)
        {
            var mouthNow = HostPart(host, BodypartType.Head);
            bandEye = Vector3.Distance(rig.Head.position, mouthNow);
            float d = Social.SocialHands.FeedGap(item, mouthNow);
            // The item at its place on the controller; with no held pose (infinite) the item's own gap.
            float place = Social.SocialHands.FeedPlaceGap(item, mouthNow);
            if (float.IsInfinity(place))
                place = d;
            // Steered by the nearer: the host's body can keep the item off while the controller goes on into the zone,
            // where the dwell counts the keep as at the mouth (#119, b48: kept 0.72 m off, its place 0.22 m, fed).
            float steer = HandScript.BandGap(d, place);
            bool kept = driver != null && driver.HeldBackBody == host;
            float nearGap = kept ? steer : Mathf.Max(d, place);
            if (bandMark < 0f)
            {
                approachMin = Mathf.Min(approachMin, d);
                placeMin = Mathf.Min(placeMin, place);
            }
            // The hand's speed comes from the real gap, so it never runs ahead of an arm still catching up (MP run 19,
            // #119: a standoff wound 1 cm a frame while the food rose from the carry put the target on the mouth).
            var fullHold =
                VRInput.HeadPosition
                + Vector3.ClampMagnitude(
                    rig.Origin.InverseTransformPoint(mouthNow) - VRInput.HeadPosition,
                    MpFeedHold
                );
            float speed = HandScript.BandSpeed(steer, bandLow, bandHigh);
            // In the band but too near A's own mouth for a squeeze to be about the host's (vanilla B: 0.23 m of the 0.25 m
            // it needs, the food 0.36 m from the host's): on through the band's near half, not back out of it.
            if (
                bandMark < 0f
                && ownGap < PeakXR.Interact.Physical.HeldGestures.AwayFromMouth + 0.05f
                && steer > bandLow + 0.01f
                && steer < bandHigh
            )
                speed = 0.15f;
            SetHand(
                left,
                HandScript
                    .Approach(
                        Script(left).Position.N(),
                        (speed >= 0f ? fullHold : LowAhead(left)).N(),
                        Mathf.Abs(speed),
                        Time.unscaledDeltaTime
                    )
                    .U()
            );
            shortFor =
                steer > bandHigh && Vector3.Distance(Script(left).Position, fullHold) < 0.02f
                    ? shortFor + Time.unscaledDeltaTime
                    : 0f;
            // So near that the carry itself is inside the band: the hand can draw back no farther, A can (b66: 9 s with the
            // food 0.28 m from their mouth), and before the food has rested in the zone for its dwell (b66 f2: the host
            // stood lower, the carry's place 0.20 m from their mouth, fed).
            closeFor =
                bandMark < 0f
                && steer < bandLow
                && Vector3.Distance(Script(left).Position, LowAhead(left)) < 0.02f
                    ? closeFor + Time.unscaledDeltaTime
                    : 0f;
            if (closeFor >= 0.15f && backSteps < 3)
            {
                backSteps++;
                closeFor = 0f;
                var away = c.Center - mouthNow;
                away.y = 0f;
                var back = c.Center + away.normalized * 0.4f;
                yield return Sampled(CarryFoodBack(left), () => NoteUse(d));
                yield return Sampled(MpStepWalk(back), () => NoteUse(d));
                yield return Sampled(EyeOverBody(), () => NoteUse(d));
                Face(HostPart(host, BodypartType.Head));
                yield return Sampled(MoveTrack(left, LowAhead(left), 0.3f), () => NoteUse(d));
                bandEnd = Now + MpBandBudget;
                continue;
            }
            // The place rests in the band and the item stays past it: the hand holds still there, so nothing else would
            // end the loop. Named by what keeps the item off, not as "never rested".
            offFor =
                bandMark < 0f && nearGap > bandHigh && place > bandLow && place < bandHigh
                    ? offFor + Time.unscaledDeltaTime
                    : 0f;
            if (offFor >= 1f)
            {
                var keeper = driver != null ? driver.HeldBackBody : null;
                // No body keeps it: the arm falls short, so a step in, as when the full hold falls short (dummy run: the
                // food 0.43 m off, its place 0.41 m, the drawn hand 0.09 m short, A's eye 1.21 m from the mouth).
                if (keeper == null && bandSteps < 3)
                {
                    offFor = 0f;
                    shortFor = 1f;
                }
                else
                {
                    offNote = F(
                        $"the food stayed {d:0.00} m from the host's mouth with its place on the controller {place:0.00} m off, in the band, for {offFor:0.0} s: {(keeper == host ? "the host's body kept it" : keeper != null ? "another body kept it" : "no body kept it")}, the drawn hand {(driver != null && driver.ReachGap(left, out float handShort) ? handShort : -1f):0.00} m short of its controller, the item {(driver != null ? driver.HeldItemGap : -1f):0.00} m from its place"
                    );
                    break;
                }
            }
            // Too far off for the full hold: a short step with the food carried back, never walked in held out.
            if (bandMark < 0f && shortFor >= 1f && bandSteps < 3)
            {
                bandSteps++;
                shortFor = 0f;
                var toward = mouthNow - c.Center;
                toward.y = 0f;
                var to = StepToBand(c, toward, steer, bandLow, bandHigh);
                // A cast can start and end inside these yields, where the loop does not look (b48).
                yield return Sampled(CarryFoodBack(left), () => NoteUse(d));
                yield return Sampled(MpStepWalk(to), () => NoteUse(d));
                yield return Sampled(EyeOverBody(), () => NoteUse(d));
                Face(HostPart(host, BodypartType.Head));
                yield return Sampled(MoveTrack(left, LowAhead(left), 0.3f), () => NoteUse(d));
                bandEnd = Now + MpBandBudget;
                continue;
            }
            if (holdHand != null)
                ownGap = PeakXR.Interact.Physical.HeldGestures.OwnMouthGap(
                    holdHand,
                    left,
                    PeakXR.Interact.Physical.HeldGestures.OwnMouth(rig.Head)
                );
            placedFor =
                steer > bandLow
                && nearGap < bandHigh
                && ownGap >= PeakXR.Interact.Physical.HeldGestures.AwayFromMouth + 0.05f
                    ? placedFor + Time.unscaledDeltaTime
                    : 0f;
            // Past the dwell with the trigger up, the ring marks the mouth (#112). The dwell starts when the hand stops,
            // the band's clock when the food enters it, and a stance push restarts the dwell, so the press waits for the
            // ring, up to MpRingWait, and a ring that never came fails by name below (#119: a 0.1 s window, closed by a
            // push 0.2 s before the press).
            ringInBand |=
                placedFor > 0f && Social.SocialHands.Instance.FeedState == HandOverState.Hint;
            if (bandMark < 0f && placedFor >= 0.5f && (ringInBand || placedFor >= MpRingWait))
            {
                bandMark = CueMark();
                squeezeAt = F(
                    $" (its place {place:0.00} m{(kept ? ", the item kept by the host's body" : "")})"
                );
                Script(left).Trigger = 1f;
            }
            if (bandMark >= 0f)
            {
                bandMin = Mathf.Min(bandMin, d);
                bandMax = Mathf.Max(bandMax, d);
            }
            NoteUse(d);
            // A use before the squeeze is the bug this step guards (#93, #119), whether or not it finishes.
            if (bandMark < 0f && useNote != null)
                break;
            // What the refusal reads (HeldGestures.MouthHint), the frame after the press's use pass.
            if (
                bandMark >= 0f
                && pressNote == null
                && PeakXR.Interact.PhysicalInteraction.UsePressed(left)
            )
                pressNote = F(
                    $"at the press: gap {d:0.00} m to the host's mouth, {ownGap:0.00} m to A's own, its place {place:0.00} m, kept by the host {kept}, hand-over owns the trigger {Social.SocialHands.Instance.HandOverOwnsTrigger}"
                );
            if (bandMark >= 0f && CueMark() - bandMark >= 0.4f)
                break;
            yield return null;
        }
        Script(left).Trigger = 0f;
        // What the zone saw before and during the squeeze, for every verdict below.
        string bandGaps = F(
            $"before the squeeze the food came within {approachMin:0.00} m of the host's mouth, its place within {GapNote(placeMin)} (zone in {Social.SocialHands.FeedRadius:0.00}, out {Social.SocialHands.FeedExitRadius:0.00}), {(bandMark >= 0f ? $"squeezed {bandMin:0.00}-{bandMax:0.00} m off{squeezeAt}" : "never squeezed")}, A's eye {bandEye:0.00} m from the mouth, {bandSteps} step(s) in, {backSteps} back"
        );
        Plugin.Log.LogInfo("[mptest] feed band: " + bandGaps);
        // Before the fed check: the loop breaks on the use's first frame, so isUsingSecondary still reads true here,
        // and a cast that has fed no one yet is this, not a feed.
        if (bandMark < 0f && useNote != null && c.data.lastConsumedItem == consumedBefore)
        {
            Fail($"{walkNote}a use-on-friend started before the squeeze: {useNote}; {bandGaps}");
            yield break;
        }
        if (item == null || item.isUsingSecondary || c.data.lastConsumedItem != consumedBefore)
        {
            Fail(
                F(
                    $"{walkNote}the host was fed {(bandMark >= 0f ? "by the squeeze beside the mouth" : "before the squeeze, as the food came beside the mouth")}: {bandGaps}; {useNote ?? "no use-on-friend seen in the band"}; {pressNote ?? "the trigger made no use press"}"
                )
            );
            yield break;
        }
        string useSeen = useNote ?? "no use-on-friend seen in the band";
        if (offNote != null)
        {
            Fail($"{walkNote}{offNote}; {bandGaps}");
            yield break;
        }
        if (bandMark < 0f)
        {
            Fail(
                F(
                    $"{walkNote}the food never rested {bandLow:0.00}-{bandHigh:0.00} m from the host's mouth, clear of A's own ({ownGap:0.00} m), for the beside-the-mouth squeeze: {bandGaps}; {useSeen}"
                )
            );
            yield break;
        }
        if (!ringInBand)
        {
            Fail(
                F(
                    $"no ring on the host's mouth with the food rested just short of it for {MpRingWait:0.0} s: {bandGaps}; {useSeen}"
                )
            );
            yield break;
        }
        yield return ExpectCue(left, DenyReason.OutOfReach, bandMark, false, 1.5f);
        if (!stepOk)
        {
            failNote +=
                "; " + (pressNote ?? "the trigger made no use press (muted)") + "; " + useSeen;
            yield break;
        }
        var bandCue = cueNote;
        // From here on: the mouth dwell can feed during the walk back in, before the hold below starts (#119).
        void SampleMouth()
        {
            if (item == null || HeldItem() != item || host == null)
                return;
            float gapNow = Social.SocialHands.FeedGap(item, HostPart(host, BodypartType.Head));
            best = Mathf.Min(best, gapNow);
            if (gapNow <= 0.18f)
                atMouth += Time.unscaledDeltaTime;
        }
        yield return Sampled(Wait(0.3f), SampleMouth);
        // Within arm's reach of the mouth again before the hold (MP run 15b, #106: A stood 1.09 m off and the 0.6 m hold
        // kept the item 0.30 m from the host's head), the food carried back so the step does not bring it there.
        yield return Sampled(CarryFoodBack(left), SampleMouth);
        yield return Sampled(MpIntoReach(host), SampleMouth);
        if (!stepOk || stepSkip != null)
            yield break;
        string fedBy =
            c.data.lastConsumedItem != consumedBefore
                ? "fed by the mouth dwell on the way back in, before the hold; "
                : "fed by resting at the mouth; ";
        Face(HostPart(host, BodypartType.Head));
        // Food at rest feeds only a friend A looks at (HandOver.DwellNeedsLook, #372), up or down a slope too.
        LookAtPoint(HostPart(host, BodypartType.Head));
        float holdFrom = Vector3.Distance(rig.Head.position, HostPart(host, BodypartType.Head));
        string standNote = F(
            $"A's eye {holdFrom:0.00} m from the host's mouth ({FlatDistance(c.Center, host.Center):0.00} m level) at the hold"
        );
        if (holdFrom > MpFeedReach)
        {
            Fail(
                "not in reach for the mouth hold after stepping in: "
                    + standNote
                    + "; "
                    + mouthStepNote
            );
            yield break;
        }
        yield return Sampled(MoveTrack(left, LowAhead(left, OfferAhead), 0.3f), SampleMouth);
        // Feeding a friend is the secondary use: its own hold time, after up to 6 s reaching the friend's head and the
        // mouth dwell. A hand-over (SocialHands.UpdateFeed, HandOver): food resting at the mouth feeds with the trigger
        // up, as at your own mouth.
        float end = Now + GameTiming.Budget(GameTiming.FeedSeconds(item), 8f);
        bool mouthShot = false;
        while (
            item != null
            && HeldItem() == item
            && Now < end
            && host != null
            && c.data.lastConsumedItem == consumedBefore
        )
        {
            var mouth = HostPart(host, BodypartType.Head);
            // The zone's own measure: the item's nearest point, not its centre (MP run 27: a lollipop's centre never
            // came within 0.2 m while its candy reached the mouth).
            SampleMouth();
            if (!mouthShot && atMouth > 0f)
            {
                mouthShot = true;
                yield return PeerShot("food-at-mouth");
            }
            // Hold the item, not the hand, on the moving mouth every frame: the hand goes where the item's offset from
            // the controller puts the item on the mouth (MP run 19: chasing the lagging item kept it at the mouth for
            // only 0.4 s in all). Eased only while still far.
            var goal = rig.Origin.InverseTransformPoint(mouth - grip.World(rig, Script(left)));
            // A real arm's length from the head, as feed-refuse (a host down a slope is not fed through the floor).
            goal =
                VRInput.HeadPosition
                + Vector3.ClampMagnitude(goal - VRInput.HeadPosition, MpFeedHold);
            SetHand(
                left,
                Vector3.Distance(goal, Script(left).Position) > 0.25f
                    ? HandScript
                        .Approach(Script(left).Position.N(), goal.N(), 1.5f, Time.unscaledDeltaTime)
                        .U()
                    : goal
            );
            yield return null;
        }
        // A feed the hold started near the end of the budget finishes its use (Item.FinishCastSecondary, Item.cs:1043)
        // before the verdict, so the step sees the feed it caused.
        if (c.data.lastConsumedItem == consumedBefore && item != null && item.isUsingSecondary)
            yield return WaitFor(
                () =>
                    item == null
                    || !item.isUsingSecondary
                    || c.data.lastConsumedItem != consumedBefore,
                GameTiming.FeedSeconds(item) + 0.5f
            );
        // Fed: the game consumes the item and unequips it a few hundred ms later (Consume, then EquipSlotRpc on B 0.2 s
        // after GetFedItemRPC in MP run 17); the checkpoint waits for that, so it does not list an item B already saw
        // gone.
        if (c.data.lastConsumedItem != consumedBefore)
            yield return WaitFor(() => HeldItem() != item, 2f);
        var note = F(
            $"{foodName} closest {GapNote(best)} to the host's head after the squeeze, {atMouth:0.0} s at the mouth, trigger up; {standNote}; {mpFrontNote}"
        );
        if (c.data.lastConsumedItem == consumedBefore)
            Fail(
                (item != null && HeldItem() == item ? "not fed: " : "item left the hand unfed: ")
                    + note
            );
        else
            stepNote = walkNote + "beside the mouth: " + bandCue + "; " + fedBy + note;
    }

    /// <summary>
    /// feed-fetch-front: food in the feed zone with its controller well off the mouth, both players still, feeds nobody
    /// (<see cref="HandOver.PlaceRadius"/>). #119's run got there by chance: the host's body held a bag fetched at their
    /// feet in the zone with the controller away. Fetched the same way, then carried past the host's head, the head keeps
    /// the bag on A's side of it, and its place on the controller stops past the limit. <see cref="SpawnSide"/> took this
    /// case out of the other fetches. The carry to the side the host stood on put the controller at the mouth (0.00 and
    /// 0.10 m in both pairings' runs), where a feed is fair, so the step never reached its check.
    /// </summary>
    IEnumerator FeedFetchFront()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        // A 0.7 m spawn along the line then lands about 0.5 m from the host (#119's run: 0.54 m).
        yield return WalkTo(HostCenter, 1.2f, true);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var host = Host();
        yield return GrabReachable(
            i => IsFood(i) && i.canUseOnFriend,
            null,
            NearItems,
            3,
            spawn: MpFood,
            spawnSide: Flat(host.Center - c.Center)
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        cpItemId = item.itemID;
        bool left = LocalHold.ItemInLeftHand;
        float consumedBefore = c.data.lastConsumedItem;
        float closest = float.MaxValue;
        float place = float.MaxValue;
        float inZone = 0f;
        bool used = false;
        void Sample()
        {
            if (item == null || HeldItem() != item || host == null)
                return;
            var mouth = HostPart(host, BodypartType.Head);
            float gap = Social.SocialHands.FeedGap(item, mouth);
            closest = Mathf.Min(closest, gap);
            if (gap <= Social.SocialHands.FeedRadius)
                inZone += Time.unscaledDeltaTime;
            place = Mathf.Min(place, Social.SocialHands.FeedPlaceGap(item, mouth));
            used |= item.isUsingSecondary || c.input.useSecondaryIsPressed;
        }
        bool Fed() => item == null || c.data.lastConsumedItem != consumedBefore;
        string Seen() =>
            F(
                $"the food came within {GapNote(closest)} of the host's mouth, {inZone:0.0} s in the zone at rest, its place on the controller no nearer than {GapNote(place)} (limit {HandOver.PlaceRadius:0.00}), {FlatDistance(c.Center, host.Center):0.00} m level"
            );
        Face(HostPart(host, BodypartType.Head));
        yield return Sampled(MoveTrack(left, FetchFrontLow(left), 0.3f), Sample);
        yield return Sampled(MpToHostFront(host), Sample);
        if (!stepOk || stepSkip != null)
            yield break;
        yield return Sampled(MpIntoReach(host), Sample);
        if (!stepOk || stepSkip != null)
            yield break;
        Face(HostPart(host, BodypartType.Head));
        // On their mouth, so that only its place on the controller keeps the food from feeding: a look elsewhere would too
        // (HandOver.DwellNeedsLook).
        LookAtPoint(HostPart(host, BodypartType.Head));
        if (Fed() || used)
        {
            SetupSkip("the walk in fed the host, so the stance never came: " + Seen());
            yield break;
        }
        if (mpReach > MpFeedReach)
        {
            Fail(
                F($"not in reach of the host's mouth: A's eye {mpReach:0.00} m off: ")
                    + mouthStepNote
            );
            yield break;
        }
        var grip = HeldGrip.Of(rig, Script(left), item);
        float past = FetchFrontPast;
        // Under the mouth: level with it the host's head, a ball of 0.38 m, keeps a TrailMix out of the zone, and only the
        // way the box happened to lie let it in (b62: 0.15 and 0.17 m from the mouth, then 0.23 and 0.40 m).
        float under = MouthTries.UnderFrom;
        // Across the line from A, against the bag's own drift: pushed past the mouth, a real friend's chest and arms took
        // it 0.3 m to their side, where it stayed 0.22-0.24 m off the mouth (c3r2: the box 0.34 m across, kept by
        // AimJoint/Torso; c4r and c1r2 by a shoulder or arm), five of six two-client rounds.
        float side = 0f;
        Vector3 Across()
        {
            var mouth = HostPart(host, BodypartType.Head);
            return Vector3.Cross(Vector3.up, Flat(mouth - rig.Head.position)).normalized;
        }
        void Centre()
        {
            if (item == null || host == null)
                return;
            float drift = Vector3.Dot(item.Center() - HostPart(host, BodypartType.Head), Across());
            side = Mathf.Clamp(
                side - drift * FetchFrontCentring * Time.unscaledDeltaTime,
                -FetchFrontMostAcross,
                FetchFrontMostAcross
            );
        }
        Vector3 PastHead()
        {
            var mouth = HostPart(host, BodypartType.Head);
            var goal =
                mouth
                + Flat(mouth - rig.Head.position) * past
                + Vector3.down * under
                + Across() * side;
            return rig.Origin.InverseTransformPoint(goal - grip.World(rig, Script(left)));
        }
        // In at A's chest, up on A's side of the host's head, then to the mouth's front: carried up from the walk-in's low
        // carry, the food caught under the host's hip, leg or arm and stayed 0.3-0.7 m under the mouth (dummy runs), and
        // every two-client round skipped here. The points hang off the mouth, not A's eye: A stands 0.4-0.6 m from it, and
        // points ahead of the eye met the host's chest.
        // Up to three ways in, as a player draws back and tries again: straight, then from either side. When their shoulder,
        // arm or chest catches the bag on the way, lowering only slides it along them, 0.22-0.28 m off (2 of 8 dummy runs,
        // five of six two-client rounds).
        int tries = 0;
        foreach (float from in FetchFrontFrom)
        {
            tries++;
            under = MouthTries.UnderFrom;
            past = FetchFrontPast;
            side = from;
            if (tries > 1)
                yield return Sampled(MoveTrack(left, FetchFrontLow(left), 0.4f), Sample);
            var mouthAt = HostPart(host, BodypartType.Head);
            var toA = Flat(rig.Head.position - mouthAt);
            var path = new[]
            {
                mouthAt + toA * FetchFrontClear + Across() * from + Vector3.down * FetchFrontChest,
                mouthAt + toA * FetchFrontClear + Across() * from + Vector3.down * under,
                mouthAt + toA * FetchFrontNear + Across() * from + Vector3.down * under,
            };
            foreach (var point in path)
                yield return Sampled(
                    MoveTrack(
                        left,
                        rig.Origin.InverseTransformPoint(point - grip.World(rig, Script(left))),
                        0.4f
                    ),
                    Sample
                );
            // Past the mouth at a hand's speed, never resting on the way, on until its place is clear of the limit.
            for (float end = Now + 3f; Now < end && !Fed() && HeldItem() == item; )
            {
                var goal = PastHead();
                bool clear =
                    Social.SocialHands.FeedPlaceGap(item, HostPart(host, BodypartType.Head))
                    >= HandOver.PlaceRadius + 0.08f;
                if (clear && Vector3.Distance(Script(left).Position, goal) < 0.03f)
                    break;
                if (!clear && Vector3.Distance(Script(left).Position, goal) < 0.03f)
                    past = Mathf.Min(past + 0.5f * Time.unscaledDeltaTime, FetchFrontMostPast);
                Centre();
                Sample();
                SetHand(
                    left,
                    HandScript
                        .Approach(Script(left).Position.N(), goal.N(), 1.5f, Time.unscaledDeltaTime)
                        .U()
                );
                yield return null;
            }
            // A use that began on the way past is judged with the place it had then: at the mouth that is a fair feed.
            if (Fed() || used)
                break;
            closest = place = float.MaxValue;
            inZone = 0f;
            // Lower until the food is in the zone, then held there past what the dwell and the cast took in #119's run (0.3 s,
            // then 1.15 s in all).
            for (
                float end = Now + 6f;
                Now < end && inZone < FetchFrontRest && !Fed() && HeldItem() == item;

            )
            {
                under = MouthTries.Lower(
                    under,
                    Social.SocialHands.FeedGap(item, HostPart(host, BodypartType.Head))
                        <= Social.SocialHands.FeedRadius,
                    Time.unscaledDeltaTime
                );
                Centre();
                SetHand(left, PastHead());
                Sample();
                yield return null;
            }
            if (inZone >= HandOver.MouthDwell || Fed() || used || HeldItem() != item)
                break;
            Plugin.Log.LogInfo(
                F($"[mptest] feed-fetch-front: way in {tries} from {from:+0.00;-0.00} m across: ")
                    + Seen()
            );
        }
        var note =
            Seen()
            + F($", aimed {under:0.00} m under it, {side:+0.00;-0.00} m across, way in {tries}; ")
            + mpFrontNote;
        bool fed = Fed();
        if (!fed && HeldItem() == item)
            yield return MoveTrack(left, FetchFrontLow(left), 0.3f);
        if ((fed || used) && place <= HandOver.PlaceRadius)
            stepSkip = "the hand stayed at the host's mouth, so the feed was fair: " + note;
        else if (fed || used)
            Fail($"the host was {(fed ? "fed" : "getting fed")} with the controller away: {note}");
        else if (inZone < HandOver.MouthDwell)
            // Their body kept it out from below too. HandOverTests.ABagKeptOnAFriendWithTheControllerAwayIsNotAtTheMouth
            // covers the rule.
            stepSkip =
                "the host's body kept the food out of the zone, so no feed proves nothing here (the gate is in HandOverTests.ABagKept...): "
                + note;
        else
            stepNote = "no feed: " + note;
    }

    /// <summary>feed-fetch-front's carry: low at the holding side, its place well under a host of the same height.</summary>
    static Vector3 FetchFrontLow(bool left)
    {
        var head = VRInput.HeadPosition;
        var right = VRInput.HeadRotation * Vector3.right;
        return head + (left ? -right : right) * 0.25f + Vector3.down * 0.85f;
    }

    /// <summary>How far (m) past the host's mouth feed-fetch-front first sends the food's place on the controller, and
    /// the most: the bag's box counts in the place's gap, so the first may read inside the limit.</summary>
    const float FetchFrontPast = 0.35f;

    /// <summary>How far (m) before the host's mouth, on A's side, feed-fetch-front brings the food before it goes past.</summary>
    const float FetchFrontNear = 0.25f;

    /// <summary>How far (m, level) in front of A's own eyes feed-side raises the food before carrying it in, clear of the
    /// host's body.</summary>
    const float OwnFaceAhead = 0.3f;

    /// <summary>How far (m, level) from the host's mouth on A's side feed-fetch-front raises the food: clear of their
    /// chest.</summary>
    const float FetchFrontClear = 0.5f;

    /// <summary>How far (m) under the host's mouth feed-fetch-front first brings the food in.</summary>
    const float FetchFrontChest = 0.4f;

    const float FetchFrontMostPast = 0.9f;

    /// <summary>How far (m) across the line from A, toward the host's side on A's right, each way in starts.</summary>
    static readonly float[] FetchFrontFrom = { 0f, 0.25f, -0.25f };

    /// <summary>How fast feed-fetch-front's aim moves across the line against the bag's drift (per second, of the drift),
    /// and the most it moves (m).</summary>
    const float FetchFrontCentring = 2f,
        FetchFrontMostAcross = 0.25f;

    /// <summary>How long (s) feed-fetch-front keeps the food in the feed zone with the controller away.</summary>
    const float FetchFrontRest = 2f;

    /// <summary>The <see cref="HandOverState"/>s a bit mask holds (bit = the state's value), for a note; "nothing"
    /// when the loop never ran.</summary>
    static string SaidNote(int said)
    {
        if (said == 0)
            return "nothing";
        var names = new List<string>();
        for (int i = 0; i < 8; i++)
            if ((said & (1 << i)) != 0)
                names.Add(((HandOverState)i).ToString());
        return string.Join("/", names);
    }

    /// <summary>A measured gap, or says none was: <c>float.MaxValue</c> is the start of a minimum no frame lowered, and
    /// printed as a number it reads as a result (#119).</summary>
    static string GapNote(float gap) => gap == float.MaxValue ? "not measured" : F($"{gap:0.00} m");

    /// <summary>
    /// feed-held-ahead: food carried ahead at chest height, no carry-back, walked in until it meets the host, then raised
    /// to their mouth. #14's "feeding is hard": the body weld keeps it on them with the hand short of its controller, and
    /// it still has to feed (<see cref="HandOver.HeldOffAtSpot"/>). Nothing may start while A walks (#93).
    /// </summary>
    IEnumerator FeedHeldAhead()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return FetchFood(i => IsFood(i) && i.canUseOnFriend);
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        cpItemId = item.itemID;
        bool left = LocalHold.ItemInLeftHand;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        float consumedBefore = c.data.lastConsumedItem;
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(
            left,
            head + (left ? -right : right) * 0.15f + Vector3.down * 0.35f + forward * 0.4f,
            0.3f
        );
        var grip = HeldGrip.Of(rig, Script(left), item);
        float startSpeed = -1f;
        var host = Host();
        var driver = AvatarPoseDriver.Of(c);
        float best = float.MaxValue;
        float placeBest = float.MaxValue;
        float keptFor = 0f;
        // From the walk on: the dwell often feeds during the step in, on the host's body keep, before the raise (#112).
        void Sample()
        {
            if (item == null || HeldItem() != item || host == null)
                return;
            var mouth = HostPart(host, BodypartType.Head);
            best = Mathf.Min(best, Social.SocialHands.FeedGap(item, mouth));
            placeBest = Mathf.Min(placeBest, Social.SocialHands.FeedPlaceGap(item, mouth));
            if (driver != null && driver.HeldBackBody == host)
                keptFor += Time.unscaledDeltaTime;
        }
        void SampleWalk()
        {
            Sample();
            if (startSpeed < 0f && item != null && item.isUsingSecondary)
                startSpeed = new Vector2(
                    c.data.avarageVelocity.x,
                    c.data.avarageVelocity.z
                ).magnitude;
        }
        yield return Sampled(WalkTo(HostCenter, 0.45f, false), SampleWalk);
        // The walk round to the host's front is a walk too: nothing may start on it either (#93).
        yield return Sampled(MpToHostFront(host), SampleWalk);
        // Twice the gate: the average decays over the stop, so only a walk's own speed is a fault.
        if (startSpeed > 2f * HandOver.StillSpeed)
        {
            Fail(F($"use-on-friend started on the walk in, A moving {startSpeed:0.00} m/s"));
            yield break;
        }
        if (!stepOk || stepSkip != null)
            yield break;
        yield return Sampled(MpStepInFront(host), Sample);
        if (!stepOk || stepSkip != null)
            yield break;
        Face(HostPart(host, BodypartType.Head));
        LookAtPoint(HostPart(host, BodypartType.Head));
        float end = Now + GameTiming.Budget(GameTiming.FeedSeconds(item), 8f);
        // The raise alone (#119): b50 and b51 failed here with no hand-over visit at all, and the whole-step minima
        // above come from the walk.
        var social = Social.SocialHands.Instance;
        float raiseFor = 0f;
        float raiseBest = float.MaxValue;
        float raisePlaceBest = float.MaxValue;
        float raiseKept = 0f;
        float raiseShort = 0f;
        int raiseSaid = 0;
        // With the host's body keeping the food, the front rule judges the food, and its place or, with that inside
        // their head, A (FeedZone.KeptFromFront).
        float foodOff = 0f;
        float placeOff = 0f;
        float feederOff = 0f;
        while (
            item != null
            && HeldItem() == item
            && Now < end
            && host != null
            && c.data.lastConsumedItem == consumedBefore
        )
        {
            var mouth = HostPart(host, BodypartType.Head);
            Sample();
            raiseFor += Time.unscaledDeltaTime;
            raiseBest = Mathf.Min(raiseBest, Social.SocialHands.FeedGap(item, mouth));
            raisePlaceBest = Mathf.Min(
                raisePlaceBest,
                Social.SocialHands.FeedPlaceGap(item, mouth)
            );
            if (driver != null && driver.HeldBackBody == host)
                raiseKept += Time.unscaledDeltaTime;
            raiseSaid |= 1 << (int)social.FeedState;
            foodOff = Social.SocialHands.OffFront(host, item.Center());
            feederOff = Social.SocialHands.OffFront(host, HostPart(c, BodypartType.Head));
            if (driver != null && driver.HeldItemGap >= 0f)
                placeOff = Social.SocialHands.OffFront(
                    host,
                    item.Center() + (driver.HeldItemPlace - item.rig.position)
                );
            var goal = rig.Origin.InverseTransformPoint(mouth - grip.World(rig, Script(left)));
            raiseShort = Mathf.Max(0f, (goal - VRInput.HeadPosition).magnitude - MpFeedHold);
            goal =
                VRInput.HeadPosition
                + Vector3.ClampMagnitude(goal - VRInput.HeadPosition, MpFeedHold);
            SetHand(
                left,
                HandScript
                    .Approach(Script(left).Position.N(), goal.N(), 1.5f, Time.unscaledDeltaTime)
                    .U()
            );
            yield return null;
        }
        if (c.data.lastConsumedItem == consumedBefore && item != null && item.isUsingSecondary)
            yield return WaitFor(
                () =>
                    item == null
                    || !item.isUsingSecondary
                    || c.data.lastConsumedItem != consumedBefore,
                GameTiming.FeedSeconds(item) + 0.5f
            );
        if (c.data.lastConsumedItem != consumedBefore)
            yield return WaitFor(() => HeldItem() != item, 2f);
        var note = F(
            $"item closest {GapNote(best)} to the host's mouth, its place on the controller {GapNote(placeBest)}, kept by the host's body {keptFor:0.0} s, {mouthStepNote}; {mpFrontNote}; in the raise ({raiseFor:0.0} s): item closest {GapNote(raiseBest)}, its place {GapNote(raisePlaceBest)}, kept {raiseKept:0.0} s, off the host's front at the end: the food {foodOff:0} deg, its place {placeOff:0} (the feed's limit {FeedZone.FrontDegrees:0}), A {feederOff:0} (within {FeedZone.FrontDegrees:0} with the hand at their face it feeds wherever the food hangs; else counts with the place inside their head, limit {FeedZone.FeederDegrees:0}), the hand last held {raiseShort:0.00} m short of the place's aim, hand-over said {SaidNote(raiseSaid)}"
        );
        if (c.data.lastConsumedItem == consumedBefore)
            Fail("raised to the host's mouth after the walk in, the food did not feed: " + note);
        else
            stepNote = "fed after a walk in with the food held ahead: " + note;
    }

    /// <summary>
    /// feed-dagger-dwell (#224): the ritual dagger (<see cref="Social.SocialHands.KillsWhenFed"/>) rests at the host's
    /// mouth from their front with the trigger up until the hand-over's own dwell has finished
    /// (<see cref="Social.SocialHands.FeedDwellReached"/>) and a while past it, and no use may start on them: a lethal
    /// feed applies only on the squeeze (<see cref="HandOver.SqueezeOnly"/>, <see cref="Social.SocialHands.FeedSqueezeOnly"/>).
    /// From behind the zone never opens (#119). The squeeze is never tried, since it kills the host.
    /// </summary>
    IEnumerator FeedDaggerDwell()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        // A trigger a timed-out step left pressed (dropped without its finally) would stab with the dagger.
        Script(true).Trigger = 0f;
        Script(false).Trigger = 0f;
        yield return null;
        yield return GrabReachable(
            i => i.name.StartsWith(MpDagger, StringComparison.Ordinal),
            null,
            NearItems,
            3,
            nextOnMiss: true,
            spawn: MpDagger
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        cpItemId = item.itemID;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var host = Host();
        var social = Social.SocialHands.Instance;
        float consumedBefore = c.data.lastConsumedItem;
        Vector3 Mouth() => HostPart(host, BodypartType.Head);
        // FeedHeldAhead's order: MpToHostFront only circles at the current radius, so the walk in comes first, at
        // feed-refuse's stand-off, which keeps the blade off the host on the walk round. The blade comes ahead only once A
        // stands in front.
        yield return CarryFoodBack(LocalHold.ItemInLeftHand);
        yield return WalkTo(HostCenter, MpSqueezeEye + 0.3f, true);
        // Every exit drops the dagger: pal-jump, next, starts with whatever A holds.
        if (!stepOk)
        {
            yield return MpDropHeld();
            yield break;
        }
        yield return MpToHostFront(host);
        if (!stepOk || stepSkip != null)
        {
            yield return MpDropHeld();
            yield break;
        }
        bool left = LocalHold.ItemInLeftHand;
        // In with the blade up beside A, then laid across: across on the way, it would meet the host's chest first. Round
        // what stands between the two before the bounded steps, as OfferFromBelow.
        yield return MpWalkAround(HostCenter, 0.8f, 5f, 2);
        Face(Mouth());
        yield return MpStepInFront(host, MpOfferEye);
        if (!stepOk || stepSkip != null)
        {
            yield return MpDropHeld();
            yield break;
        }
        float gap = Vector3.Distance(rig.Head.position, Mouth());
        if (gap > MpAcrossReach)
        {
            SetupSkip(
                F(
                    $"not in reach of the host's mouth after stepping in: A's eye {gap:0.00} m from it, reach {MpAcrossReach:0.00} m; {mouthStepNote}; {mpFrontNote}"
                )
            );
            yield return MpDropHeld();
            yield break;
        }
        Face(Mouth());
        LookAtPoint(Mouth());
        yield return CarryFoodBack(left);
        yield return HoldingHandSettled();
        LayAcross(left, item, out var half);
        yield return HoldingHandSettled();
        var grip = HeldGrip.Of(rig, Script(left), item);
        float wanted = MouthTries.Across(
            half.y,
            half.z,
            HeldItemScale.Factor(item),
            out float ahead,
            out float under
        );
        // Before the mouth on A's side, and under it; nearer while its place reads over DaggerPlaceAim. The host's body
        // keeps the blade itself off on every try and the dwell runs on its place on the controller (#119), which the
        // reds held 0.24-0.28 m off against the 0.22 m zone (dummy runs).
        float inward = 0f;
        Vector3 Chin(float skew) =>
            Mouth()
            + Flat(rig.Head.position - Mouth())
                * Mathf.Max(0f, ahead + MouthTries.SkewAhead(skew) - inward)
            + Vector3.down * under;
        // Five times the mouth dwell, and well past HandOver.Grace.
        const float DaggerAfterDwell = 1.5f;
        var tries = new MouthTries(across: true);
        float skewed = 0f;
        float end = Now + 15f;
        float best = float.MaxValue;
        // Its place, in the zone or not, and how long it stayed there on end: at rest at their mouth the dwell owes an
        // answer, passing through it none (b66: 0.12 m from the mouth for a moment on the way).
        float placeEver = float.MaxValue;
        float placeBest = float.MaxValue;
        float placeFor = 0f;
        float placeRest = 0f;
        float inZoneFor = 0f;
        float maxOff = 0f;
        float dwellAt = -1f;
        // The dwell finished on the dagger itself at rest in the zone: the hand-over also counts one their body keeps off.
        bool ownDwell = false;
        float lastTryAt = float.PositiveInfinity;
        bool used = false;
        var lastState = HandOverState.None;
        while (
            Now < end
            // Ends on the dagger's own rest in the zone; kept off by the host's body, it is brought in again another way.
            && !(ownDwell && tries.Rested >= DaggerAfterDwell)
            && !(tries.Last && dwellAt >= 0f && Now >= lastTryAt + 2f * DaggerAfterDwell)
            && item != null
            && HeldItem() == item
            && host != null
            && !host.data.dead
            && c.data.lastConsumedItem == consumedBefore
        )
        {
            float gapNow = Social.SocialHands.FeedGap(item, Mouth());
            best = Mathf.Min(best, gapNow);
            float placeNow = Social.SocialHands.FeedPlaceGap(item, Mouth());
            placeEver = Mathf.Min(placeEver, placeNow);
            placeFor = placeNow <= HandOver.PlaceRadius ? placeFor + Time.unscaledDeltaTime : 0f;
            placeRest = Mathf.Max(placeRest, placeFor);
            tries.Update(gapNow, placeNow, Time.unscaledDeltaTime);
            if (!Mathf.Approximately(tries.Skew, skewed))
            {
                HoldTurn(
                    left,
                    Quaternion.AngleAxis(tries.Skew - skewed, Vector3.up) * Script(left).Rotation
                );
                skewed = tries.Skew;
            }
            if (tries.Last && !tries.Back && float.IsPositiveInfinity(lastTryAt))
                lastTryAt = Now;
            if (gapNow <= Social.SocialHands.FeedRadius)
            {
                inZoneFor += Time.unscaledDeltaTime;
                placeBest = Mathf.Min(placeBest, Social.SocialHands.FeedPlaceGap(item, Mouth()));
                maxOff = Mathf.Max(maxOff, Social.SocialHands.OffFront(host, rig.Head.position));
                lastState = social.FeedState;
            }
            if (dwellAt < 0f && social.FeedDwellReached)
                dwellAt = Now;
            ownDwell |= social.FeedDwellReached && tries.Rested >= HandOver.MouthDwell;
            used |=
                item.isUsingSecondary
                || item.isUsingPrimary
                || social.FeedState == HandOverState.Apply;
            // As feed-refuse drives it, but all the way to its place: that is clear of their body. The trigger and grip stay
            // as they are.
            inward =
                Social.SocialHands.FeedPlaceGap(item, Mouth()) > DaggerPlaceAim
                    ? Mathf.Min(
                        inward + DaggerInwardSpeed * Time.unscaledDeltaTime,
                        DaggerInwardMost
                    )
                    : inward;
            OfferStep(
                left,
                grip,
                Chin(tries.Skew),
                float.PositiveInfinity,
                tries,
                CarriedBack(left),
                MpAcrossHold
            );
            yield return null;
        }
        // A use the dwell started late still shows within a second, trigger up.
        yield return Sampled(
            Wait(1f),
            () =>
                used |=
                    item != null
                    && (
                        item.isUsingSecondary
                        || item.isUsingPrimary
                        || social.FeedState == HandOverState.Apply
                    )
        );
        // mp-check reads it: a run whose dagger the host's body kept off all along leaves #224 untested.
        Extra("mouthDwell", ownDwell);
        var note = F(
            $"{MpDagger} {inZoneFor:0.0} s in the zone at the host's mouth, {tries.Longest:0.0} s on end in {tries.Try + 1} approach(es) (closest {GapNote(best)}, its place {GapNote(placeBest)}, zone {Social.SocialHands.FeedRadius:0.00}), laid across {ahead:0.00} m before the mouth and {under:0.00} m under it for {wanted:0.00} m, box half {half.x:0.00} x {half.y:0.00} x {half.z:0.00} m, the dwell {(dwellAt >= 0f ? "finished" : "never finished")}, up to {maxOff:0} deg off their front, hand-over last {lastState}; {mouthStepNote}; {mpFrontNote}"
        );
        if (host != null && host.data.dead)
            Fail("the dagger sacrificed the host on the dwell: " + note);
        // A checkpoint sacrifice leaves the host alive: it shows only as a use.
        else if (used || c.data.lastConsumedItem != consumedBefore || HeldItem() != item)
            Fail("a use started on the host from the dwell, no squeeze: " + note);
        else if (dwellAt < 0f && placeRest < 2f * HandOver.MouthDwell)
            SetupSkip(
                F(
                    $"the dagger's place never rested at the host's mouth (nearest {placeEver:0.00} m, {placeRest:0.0} s on end): "
                ) + note
            );
        else if (dwellAt < 0f)
            Fail(
                "the hand-over's dwell never finished at the host's mouth, so it went untested: "
                    + note
            );
        else
            stepNote =
                (
                    ownDwell
                        ? "no use and the host alive after the dagger sat through the dwell at their mouth: "
                        : "no use and the host alive, but the dagger never rested at their mouth itself: "
                ) + note;
        // The checkpoint comes after this, so its item is empty; the dagger stays on the ground, no later step fetches.
        yield return MpDropHeld();
    }

    /// <summary>After a step in: the head over the body again, as a player steps after it in the room. The bodies meet and
    /// the view stays 0.3 to 0.45 m behind A's, so the arm fell that much short of the host's mouth, and the stance walk
    /// took A back out to the head (b66: feed, feed-refuse and the dagger).</summary>
    static IEnumerator EyeOverBody()
    {
        if (RigDriver.HeadOffBodyDebt > 0.15f)
            yield return RecenterHead(VRRig.Instance);
    }

    /// <summary>Where a step in brings A's middle so the hand's full hold reaches the band, and never into the host
    /// (<see cref="MpBodiesMeet"/>): aimed at a point inside them, the walk overran it, turned round and walked A back
    /// out, three times over (b66: the Compass rested 0.84 m from their mouth).</summary>
    static Vector3 StepToBand(Character c, Vector3 toward, float steer, float low, float high) =>
        c.Center
        + toward.normalized
            * Mathf.Clamp(
                steer - 0.5f * (low + high) + 0.1f,
                0f,
                Mathf.Max(0f, toward.magnitude - MpBodiesMeet)
            );

    /// <summary>Brings the held item to rest just short of the host's mouth with the hand alone, speed from the measured
    /// gap, a short step in when the full hold falls short, until <paramref name="done"/>; the last gap in
    /// <see cref="bandGap"/>.</summary>
    IEnumerator MpRestInBand(bool left, Item item, Character host, Func<bool> done)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        float shortFor = 0f;
        int steps = 0;
        yield return MoveTrack(left, LowAhead(left), 0.3f);
        // The item goes to the mouth, not the hand, and from under it (MouthTries): with the hand on the line to the mouth a
        // Compass hung 0.1 m over it, met the host's head and rested 0.55 m off, its place in the band (#112, b66).
        var grip = item != null ? HeldGrip.Of(rig, Script(left), item) : default;
        float under = MouthTries.UnderFrom;
        for (
            float end = Now + MpBandBudget;
            Now < end && item != null && HeldItem() == item && !done();

        )
        {
            var mouth = HostPart(host, BodypartType.Head);
            bandGap = Social.SocialHands.FeedGap(item, mouth);
            // Steered by the nearer of the item and its place, as feed: the host's body can keep the item off while the
            // hand goes on (b62: the Compass caught on their head 0.9 m from the mouth, the controller at it).
            float place = bandPlace = Social.SocialHands.FeedPlaceGap(item, mouth);
            float steer = float.IsInfinity(place) ? bandGap : HandScript.BandGap(bandGap, place);
            // Its place in the band and the item still kept off it: lower, until it comes in under their head, and on
            // through the band. Lowered by the feed-fetch-front's 0.4 m the place itself stayed 0.41 m off, and the
            // host's arm kept the Compass past the band's end (b66).
            bool kept = steer <= MpBandHigh && bandGap > MpBandHigh;
            if (kept)
                under = Mathf.Min(
                    MouthTries.Lower(under, false, Time.unscaledDeltaTime),
                    MpBandUnder
                );
            var fullHold =
                VRInput.HeadPosition
                + Vector3.ClampMagnitude(
                    rig.Origin.InverseTransformPoint(
                        mouth + Vector3.down * under - grip.World(rig, Script(left))
                    ) - VRInput.HeadPosition,
                    MpFeedHold
                );
            float speed = HandScript.BandSpeed(steer, MpBandLow, MpBandHigh);
            if (kept && steer > MpBandLow + 0.01f)
                speed = 0.15f;
            SetHand(
                left,
                HandScript
                    .Approach(
                        Script(left).Position.N(),
                        (speed >= 0f ? fullHold : LowAhead(left)).N(),
                        Mathf.Abs(speed),
                        Time.unscaledDeltaTime
                    )
                    .U()
            );
            // Their body keeps the item off and the arm is out: nearer, as when the hold falls short.
            shortFor =
                (steer > MpBandHigh || kept)
                && Vector3.Distance(Script(left).Position, fullHold) < 0.02f
                    ? shortFor + Time.unscaledDeltaTime
                    : 0f;
            if (shortFor >= 1f && steps < 3)
            {
                steps++;
                shortFor = 0f;
                yield return CarryFoodBack(left);
                var toward = mouth - c.Center;
                toward.y = 0f;
                var to = StepToBand(c, toward, steer, MpBandLow, MpBandHigh);
                yield return MpWalkBounded(() => to, 0.1f, 3f);
                yield return EyeOverBody();
                Face(HostPart(host, BodypartType.Head));
                yield return MoveTrack(left, LowAhead(left), 0.3f);
                end = Now + MpBandBudget;
                continue;
            }
            yield return null;
        }
    }

    /// <summary>
    /// <see cref="MpRestInBand"/> for a host lower down the slope (feed-refuse, #112): the item, turned to lie level ahead
    /// of the hand, comes down before their face first (<see cref="MouthTries.FromAbove"/>) and rests under the head's
    /// ball with its nearest point in the band, the hand still. How far before the mouth it stops is steered by the nearer
    /// of the item and its place, as there. Brought along the old way from a lower host's side the item went into the
    /// zone, then rested 0.73 m off (worn-pack, rig runs).
    /// </summary>
    IEnumerator MpRestInBandFromAbove(
        bool left,
        Item item,
        Character host,
        HeldGrip grip,
        Func<bool> done
    )
    {
        var rig = VRRig.Instance;
        float ahead = MpBandAboveStart;
        const float mid = (MpBandLow + MpBandHigh) * 0.5f;
        for (
            float end = Now + MpBandBudget;
            Now < end && item != null && HeldItem() == item && !done();

        )
        {
            var mouth = HostPart(host, BodypartType.Head);
            bandGap = Social.SocialHands.FeedGap(item, mouth);
            float place = bandPlace = Social.SocialHands.FeedPlaceGap(item, mouth);
            float steer = float.IsInfinity(place) ? bandGap : HandScript.BandGap(bandGap, place);
            // Still once in the band (the near dwell wants the hand still); else in or out at 0.1 m/s.
            if (steer < MpBandLow + 0.01f || steer > MpBandHigh - 0.01f)
                ahead = Mathf.Clamp(
                    ahead + Mathf.Sign(mid - steer) * 0.1f * Time.unscaledDeltaTime,
                    0f,
                    0.9f
                );
            var placeWorld =
                rig.Origin.TransformPoint(Script(left).Position) + grip.World(rig, Script(left));
            var at = MouthTries
                .FromAbove(
                    mouth.N(),
                    rig.Head.position.N(),
                    placeWorld.N(),
                    MouthTries.FirstHeight,
                    ahead
                )
                .U();
            var goal =
                VRInput.HeadPosition
                + Vector3.ClampMagnitude(
                    rig.Origin.InverseTransformPoint(at - grip.World(rig, Script(left)))
                        - VRInput.HeadPosition,
                    MpAboveHold
                );
            SetHand(
                left,
                Vector3.Distance(goal, Script(left).Position) > 0.01f
                    ? HandScript
                        .Approach(Script(left).Position.N(), goal.N(), 0.4f, Time.unscaledDeltaTime)
                        .U()
                    : goal
            );
            yield return null;
        }
    }

    /// <summary>The hand up at the holding shoulder and back, so an item lying 0.33 m ahead of it stays clear of the host: with a host lower down the slope the hip, where the
    /// food is carried back, still lay in their near band 0.88 m away, so a visit there never ended (rig runs).</summary>
    static Vector3 ClearOfHost(bool left)
    {
        HeadFrame(out var head, out var forward, out var right);
        return head + (left ? -right : right) * 0.3f + Vector3.up * 0.1f - forward * 0.3f;
    }

    /// <summary>How far (m) from the eye the hand goes in an offer from above (feed-refuse, #112): a Compass lying level
    /// 0.34 m ahead of the hand, its place 0.12 m under a mouth 0.45-0.5 m under the eye, puts the hand 0.62-0.74 m out,
    /// both 0.45 m before the mouth and at it. At the feeds' bent arm (<see cref="MpFeedHold"/>) it stopped 0.1 m over
    /// the try's height and the item never went in; at a whole arm (<see cref="MpArmReach"/>) the drawn hand fell 0.3-0.5 m
    /// behind its controller (rig runs).</summary>
    const float MpAboveHold = 0.75f;

    /// <summary>How much (m) of the hand's reach <see cref="MouthTries.TipToReach"/> leaves spare for the body's sway.</summary>
    const float MpAboveReachSpare = 0.02f;

    /// <summary>Where <see cref="MpRestInBandFromAbove"/> first stops the item's place before the mouth (m): the band's
    /// middle plus about half a Compass.</summary>
    const float MpBandAboveStart = 0.45f;

    /// <summary>The lowest (m) under the host's mouth <see cref="MpRestInBand"/> brings the item: less than the band's near
    /// end, so its place can still go through the band.</summary>
    const float MpBandUnder = 0.25f;

    /// <summary>The nearest point of the item from the mouth at the last frame of <see cref="MpRestInBand"/> (m), and the
    /// same at its place on the controller.</summary>
    float bandGap;
    float bandPlace;

    /// <summary>The band just short of the mouth (m, the zone's own measure, SocialHands.FeedGap): past the zone's exit
    /// radius, not its entry, and inside the radius where a press says "closer" (MP run 17, #111).</summary>
    const float MpBandLow = Social.SocialHands.FeedExitRadius + 0.02f;

    const float MpBandHigh = Social.SocialHands.NearFriendRadius - 0.03f;

    /// <summary>
    /// Where the hand (tracking space) waits before it goes up to the host's mouth and draws back to: low and ahead, as
    /// <see cref="FeedHeldAhead"/> carries its food, the one step that fed in every round of b62. Two
    /// faces are in the way otherwise. The feeder's own: straight up from the carry, or drawn back toward the eyes, the
    /// food passed their mouth and they took the bite (b62, #119: no trigger needed). The host's: the head's
    /// collider is a ball with its middle over the mouth's spot (<see cref="MouthTries"/>), so an item brought in level
    /// with the face stops on it outside the feed zone; from a little below the way is open (#112, #224).
    /// </summary>
    static Vector3 LowAhead(bool left, float ahead = 0.35f)
    {
        HeadFrame(out var head, out var forward, out var right);
        return head + (left ? -right : right) * 0.15f + Vector3.down * 0.5f + forward * ahead;
    }

    /// <summary>How far ahead (m) <see cref="LowAhead"/> is at arm's length of the host: short of their chest.</summary>
    const float OfferAhead = 0.2f;

    /// <summary>The food low at the holding side and a little back, out of a host's mouth zone on the walk in.</summary>
    IEnumerator CarryFoodBack(bool left) =>
        // MoveTrack itself, not a wrapper around it: a caller's MoveNext gets every frame (FeedFetchFront).
        MoveTrack(left, CarriedBack(left), 0.3f);

    /// <summary>Where <see cref="CarryFoodBack"/> holds the hand (tracking space).</summary>
    static Vector3 CarriedBack(bool left)
    {
        HeadFrame(out var head, out var forward, out var right);
        return head + (left ? -right : right) * 0.3f + Vector3.down * 0.6f - forward * 0.1f;
    }

    // ---------------------------------------------------------------- movement and hands

    /// <summary>Walks on the move stick, turning the rig toward the target (a snap or smooth turn would do the same),
    /// until within <paramref name="stop"/> m on the level. Stuck for 5 s fails when <paramref name="mustArrive"/>.</summary>
    IEnumerator WalkTo(Func<Vector3> target, float stop, bool mustArrive)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        bool hand = !VRInput.LeftHanded;
        var last = c.Center;
        float progress = Now;
        while (true)
        {
            var to = target() - c.Center;
            to.y = 0f;
            float distance = to.magnitude;
            if (distance <= stop)
                break;
            float angle = Vector3.SignedAngle(Flat(rig.Head.forward), to, Vector3.up);
            float turn = 150f * Time.unscaledDeltaTime;
            if (Mathf.Abs(angle) > 3f)
                rig.RotateYaw(Mathf.Clamp(angle, -turn, turn));
            Script(hand).Stick = Mathf.Abs(angle) < 35f ? Vector2.up : Vector2.zero;
            if ((c.Center - last).sqrMagnitude > 0.09f)
            {
                last = c.Center;
                progress = Now;
            }
            else if (Now - progress > 5f)
            {
                Script(hand).Stick = Vector2.zero;
                if (mustArrive)
                    Fail($"stuck {distance:0.0} m short of the goal");
                yield break;
            }
            yield return null;
        }
        Script(hand).Stick = Vector2.zero;
        yield return Wait(0.5f);
    }

    static void Face(Vector3 world)
    {
        var rig = VRRig.Instance;
        rig.RotateYaw(
            Vector3.SignedAngle(Flat(rig.Head.forward), Flat(world - rig.Head.position), Vector3.up)
        );
    }

    /// <summary>
    /// Grabs the first of up to three ground items (<paramref name="first"/>, then the nearest matching
    /// <paramref name="ok"/>) that the walk actually reaches; one on a ledge or behind rock is passed over (MP run 7:
    /// holster walked into rock 4.2 m short of the thrown drink). SKIP when none can be reached.
    /// </summary>
    /// <remarks>With <paramref name="nextOnMiss"/> (a step whose subject is not the pickup), an item the grip closed on
    /// and did not take is passed over for the next, and only the last miss fails (MP run 13, #100: a Bugle rolled
    /// onto a 45 degree slope under the reaching hand and vr.434 never reached its pointing).
    /// With <paramref name="spawn"/> (a prefab name) the host first spawns one at A's feet (<see cref="MpRequest.SpawnItem"/>)
    /// (on <paramref name="spawnSide"/>, by default <see cref="SpawnSide"/>)
    /// and that is the first try. Candidates lie within <see cref="MpFetchRange"/> of the host and the tries stop after
    /// <see cref="MpFetchSeconds"/> (MP run 15, #103: a fetch for food 175 m off ran out its step and stranded A).</remarks>
    IEnumerator GrabReachable(
        Func<Item, bool> ok,
        Item first = null,
        float range = NearItems,
        int tries = 3,
        bool nextOnMiss = false,
        string spawn = null,
        Vector3? spawnSide = null
    )
    {
        var c = Character.localCharacter;
        string spawnNote = "";
        // The item this step spawned itself (not one a caller found lying on the ground).
        bool spawnedFirst = false;
        if (spawn != null && first == null)
        {
            // Under a-host B is not the master and cannot spawn: A does it here, with the ask's optional outcome.
            if (MpAHosts)
            {
                askResult = MpSpawnItem(spawn, spawnSide ?? SpawnSide(c), out askNote)
                    ? AskResult.Ok
                    : AskResult.Refused;
                if (AskFailed)
                    Plugin.Log.LogWarning("[mptest] " + askNote);
            }
            else
                yield return Ask(
                    MpRequest.SpawnItem,
                    5f,
                    spawnSide ?? SpawnSide(c),
                    spawn,
                    optional: true
                );
            if (!AskFailed)
            {
                bool Spawned(Item x) => ok(x) && x.name.StartsWith(spawn, StringComparison.Ordinal);
                yield return WaitFor(() => NearestGround(Spawned, null, 3f) != null, 3f);
                first = NearestGround(Spawned, null, 3f);
                if (first == null)
                    spawnNote = $"; the host's {spawn} did not show within 3 m";
            }
            else
                spawnNote = "; " + askNote;
            spawnedFirst = first != null;
            // The nearest match goes first then, whatever it is (#112: a Frisbee on a run that asked for a Compass).
            if (first == null || !OnReachableGround(first, spawnedFirst))
                Plugin.Log.LogInfo(
                    $"[mptest] {spawn} is not the first reach{(first != null ? ": " + GroundNote(first) : spawnNote)}"
                );
        }
        var tried = new HashSet<Item>();
        string missed = null;
        float giveUp = Now + MpFetchSeconds;
        float lastFar = 0f;
        float lastShort = 0f;
        for (int i = 0; i < tries && Now < giveUp; i++)
        {
            // Nearest first, and only one a player can pick up off the ground (OnReachableGround).
            var item =
                i == 0 && first != null && OnReachableGround(first, spawnedFirst)
                    ? first
                    : NearestGround(
                        x => ok(x) && !tried.Contains(x) && NearHost(x) && OnReachableGround(x),
                        null,
                        range
                    );
            if (item == null)
                break;
            tried.Add(item);
            lastFar = FlatDistance(item.Center(), c.Center);
            // Bounded, so far tries still fit the step (walking 4 m/s), with one sidestep round a blocker.
            yield return MpWalkAround(
                () => item != null ? item.Center() : Character.localCharacter.Center,
                0.55f,
                5f + Vector3.Distance(item.Center(), Character.localCharacter.Center) / 3f,
                1
            );
            var to = item != null ? item.Center() - Character.localCharacter.Center : Vector3.zero;
            to.y = 0f;
            lastShort = to.magnitude;
            if (item == null || to.magnitude > 0.8f)
                continue;
            yield return GrabWorld(item);
            if (stepOk || !nextOnMiss)
                yield break;
            missed = failNote;
            failNote = null;
            stepOk = true;
            // A grip on air takes what the view aims at (the vanilla run of #100: a Guidebook lying near), which this
            // step did not fetch.
            yield return MpDropHeld();
            if (HeldItem() != null)
            {
                Fail(missed + "; and the grip took " + HeldItem().name + ", which would not drop");
                yield break;
            }
            // One that slid off under the hand is reached for again, as a player does.
            if (grabMoved)
                tried.Remove(item);
        }
        if (missed != null)
            Fail(missed + $" (the last of {tried.Count} tried){spawnNote}");
        else
            SetupSkip(
                F(
                    $"no reachable item among {tried.Count} tried within {MpFetchRange:0} m of the host{(tried.Count > 0 ? $"; the last lay {lastFar:0.0} m off and the walk stopped {lastShort:0.0} m short" : "")}{(Now >= giveUp ? $"; gave up after {MpFetchSeconds:0} s" : "")}{spawnNote}"
                )
            );
    }

    /// <summary>The side of A the host spawns an item on: away from the host, so A turns away to fetch it. Along A's
    /// look it lands at the feet of a host A is facing, and the lift and the carry both end up on the host (#119: the
    /// mouth dwell fed them 2 s after the pickup, A standing still; #112: a Compass out of sight behind them).</summary>
    static Vector3 SpawnSide(Character c)
    {
        var host = Host();
        return host != null ? Flat(c.Center - host.Center) : Flat(VRRig.Instance.Head.forward);
    }

    /// <summary>How far (m) from the host a step goes for an item, so it never strands A away from the host (#103).</summary>
    const float MpFetchRange = 15f;

    /// <summary>How long (s) <see cref="GrabReachable"/> tries before it skips, well inside any step's budget.</summary>
    const float MpFetchSeconds = 60f;

    /// <summary>The food the steps ask the host for: one-hand, feeds a friend, and packs take it.</summary>
    const string MpFood = "TrailMix";

    /// <summary>The food feed asks for: its pivot sits 0.38 m from the far end of its box, where <see cref="MpFood"/>'s
    /// is nearly in the box, so it proves the zone's own measure at the held place (#119).</summary>
    const string MpFeedFood = "Apple Berry Red";

    /// <summary>A plain one-hand item with no use of its own (feed-refuse, a full hand).</summary>
    const string MpPlainItem = "Compass";

    /// <summary>A lethal use-on-friend item for feed-dagger-dwell (#224).</summary>
    const string MpDagger = "RitualDagger";

    /// <summary>An item a second hand can join at its centre (OptionalTwoHand): vr.14's first pick. A book joins only at
    /// its offered edge or tray since 1a98e41f (#311).</summary>
    const string MpTwoHandItem = "RopeSpool";

    static bool NearHost(Item item)
    {
        var host = Host();
        return host == null || FlatDistance(item.Center(), host.Center) <= MpFetchRange;
    }

    /// <summary>Food the way the other steps get an item: the host spawns some at A's feet, else the nearest reachable
    /// food lying near the host (<see cref="GrabReachable"/>). SKIP with the reason when none turns up.</summary>
    IEnumerator FetchFood(Func<Item, bool> food)
    {
        yield return GrabReachable(
            food,
            null,
            NearItems,
            3,
            spawn: MpFood,
            spawnSide: LevelSpawnSide(Character.localCharacter)
        );
    }

    /// <summary><see cref="SpawnSide"/> turned up to 60 degrees either way onto the flattest ground where the spawn lands
    /// (0.7 m out, as both spawners place it): on a 14 degree slope the hand stopped 0.32 m short of a spawned TrailMix and
    /// feed-bag-aside failed before it began (c1r).</summary>
    static Vector3 LevelSpawnSide(Character c)
    {
        var away = SpawnSide(c);
        if (c == null)
            return away;
        var best = away;
        float flattest = float.MaxValue;
        foreach (float turn in SpawnTurns)
        {
            var dir = Quaternion.Euler(0f, turn, 0f) * away;
            if (!Terrain(c.Center + dir * 0.7f + Vector3.up, Vector3.down, 4f, out var ground))
                continue;
            // A degree's tie keeps the earlier, straighter heading.
            float slope = Vector3.Angle(ground.normal, Vector3.up);
            if (slope < flattest - 1f)
            {
                flattest = slope;
                best = dir;
            }
        }
        return best;
    }

    static readonly float[] SpawnTurns = { 0f, -30f, 30f, -60f, 60f };

    /// <summary>How far (m) a hand follows an item from where it lay; past it the item slid off and is not chased.</summary>
    const float GripFollow = 0.3f;

    /// <summary>How much longer (s) a pickup waits for a host who has not answered: Photon gives a silent client up after
    /// 10 s.</summary>
    const float MpHostAway = 10f;

    /// <summary>The last <see cref="GrabWorld"/> missed an item that had moved past <see cref="GripNudged"/>.</summary>
    bool grabMoved;

    /// <summary>How far (m) an item moved under a missed reach to get another try: the hand follows it to
    /// <see cref="GripFollow"/>, but a Guidebook on a 14 degree slope slid 0.20 m and the grip still missed by 0.16 m (#100).</summary>
    const float GripNudged = 0.1f;

    /// <summary>Walks to a ground item and closes the right hand on it (vr.10's grab, on an item the level spawned).</summary>
    IEnumerator GrabWorld(Item world)
    {
        if (world == null)
        {
            Fail($"no item on the ground within {NearItems:0} m");
            yield break;
        }
        ushort id = world.itemID;
        string label = world.name;
        cpItemId = id;
        var c = Character.localCharacter;
        // A round item the walk bumps rolls on (MP run 20: a coconut came to rest 8-9 m off and the hand was sent
        // after it, a pose B rejected as implausible): let it settle and walk again while it lies out of reach.
        for (int walk = 0; walk < 3; walk++)
        {
            yield return WalkTo(
                () => world != null ? world.Center() : Character.localCharacter.Center,
                0.55f,
                true
            );
            if (!stepOk)
                yield break;
            if (world == null || world.itemState != ItemState.Ground)
            {
                Fail(label + " is gone");
                yield break;
            }
            // An item the walk ended on top of is underfoot, out of a standing hand's reach and under the body: step
            // back from it first (MP run 17: a Compass at A's feet, the hand sent 1.5 m down and behind, the grip found
            // nothing).
            var under = world.Center() - c.Center;
            under.y = 0f;
            if (under.magnitude < 0.35f)
            {
                var back =
                    c.Center
                    - (
                        under.sqrMagnitude > 1e-4f
                            ? under.normalized
                            : Flat(VRRig.Instance.Head.forward)
                    ) * 0.5f;
                yield return MpWalkBounded(() => back, 0.15f, 3f);
            }
            yield return WaitFor(
                () =>
                    world == null || world.rig == null || world.rig.linearVelocity.magnitude < 0.1f,
                2f
            );
            if (world == null || FlatDistance(world.Center(), c.Center) <= 1.2f)
                break;
        }
        if (world == null || world.itemState != ItemState.Ground)
        {
            Fail(label + " is gone");
            yield break;
        }
        // Within a squat's reach of the eye, not only of the body's centre (MP run 21: a granola bar 0.79 m out from
        // the eye, past reach even stooped 0.89 m): step in toward it.
        var eyeNow = VRRig.Instance.Head.position;
        if (FlatDistance(eyeNow, world.Center()) > 0.5f)
        {
            var near = world.Center();
            yield return MpWalkBounded(() => near, 0.45f, 3f);
        }
        Face(world.Center());
        yield return Wait(0.3f);
        const bool left = false;
        yield return GripTo(left, 0f, 0.05f);
        var at = GripPoint(world);
        var lay = world.Center();
        // Stooping as a player squats for something low (ReachDown); standing again after the grab. The hand follows
        // the item only while it stays near where it lay: one the hand nudges off down a slope is not chased.
        yield return ReachDown(
            left,
            () =>
            {
                if (world != null && (world.Center() - lay).sqrMagnitude < GripFollow * GripFollow)
                    at = GripPoint(world);
                return CapToReach(at);
            },
            0.6f
        );
        // The capped hand stopped short of it (MP run 33: 0.28 m, stooped 0.49 m): step in toward it and reach again.
        if (world != null && Vector3.Distance(VRRig.Instance.Hand(left).position, at) > 0.15f)
        {
            headDrop = 0f;
            var closer = world.Center();
            yield return MpWalkBounded(() => closer, 0.35f, 3f);
            Face(world.Center());
            yield return Wait(0.3f);
            yield return ReachDown(
                left,
                () =>
                {
                    if (
                        world != null
                        && (world.Center() - lay).sqrMagnitude < GripFollow * GripFollow
                    )
                        at = GripPoint(world);
                    return CapToReach(at);
                },
                0.6f
            );
        }
        if (OverReach(left) is { } far)
        {
            headDrop = 0f;
            Fail(
                F(
                    $"{label} out of reach: {far}; it lies {(world != null ? Vector3.Distance(world.Center(), lay) : -1f):0.00} m from where the reach began"
                )
            );
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        bool Got() => HeldItem() != null && HeldItem().itemID == id;
        float asked = Now;
        yield return WaitFor(Got, 3f);
        // The game hides the item until the master answers (Item.cs:590; a refusal shows it again, :601). A host whose
        // network is away for 5 s (mp-check's back) answers that much later (b66, #145: 5.4 s, and the spool came to hand
        // after the step had failed). An item the game never asked for stays in sight and fails at 3 s as before.
        bool Waiting() => !Got() && (world == null || !world.gameObject.activeInHierarchy);
        bool late = Waiting();
        if (late)
            yield return WaitFor(() => !Waiting(), MpHostAway);
        if (!Got())
            Fail(
                F(
                    $"{label} not picked up{(Waiting() ? F($", the host silent on it for {Now - asked:0.0} s") : "")} ({Vector3.Distance(VRRig.Instance.Hand(left).position, at):0.00} m from the hand to where it was aimed, the item now {(world != null ? PeakXR.Interact.ItemGrabShape.Distance(world, VRRig.Instance.Hand(left).position, out _) : -1f):0.00} m from it and {(world != null ? Vector3.Distance(world.Center(), lay) : -1f):0.00} m from where it lay, stooped {headDrop:0.00} m; {GroundNote(world)}; {PeakXR.Interact.PhysicalInteraction.LastGripNote})"
                )
            );
        headDrop = 0f;
        grabMoved = !stepOk && world != null && Vector3.Distance(world.Center(), lay) > GripNudged;
        if (!stepOk)
            yield break;
        // What was fetched, not what is held: a later failure appends this note (MP run 17: "holding TrailMix" after
        // the host had eaten it).
        stepNote =
            "fetched "
            + label
            + (late ? F($" (the host answered only after {Now - asked:0.0} s)") : "");
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(left, Rest(head, forward, right).Position, 0.4f);
    }

    /// <summary>Where a hand takes a ground item: its centre, or for a big item (MP run 21: a Shell Big, centre 0.41 m
    /// up and inside it, "out of sight" from the eye) the point of its solid surface nearest the eye, as a hand closes
    /// on the side a player sees.</summary>
    static Vector3 GripPoint(Item item)
    {
        var centre = item.Center();
        var eye = VRRig.Instance.Head.position;
        var best = SolidCollider(item);
        if (best == null || best.bounds.extents.magnitude < 0.15f)
            return centre;
        var surface = best.ClosestPoint(eye);
        var outward = eye - surface;
        return surface + (outward.sqrMagnitude > 1e-6f ? outward.normalized * 0.02f : Vector3.zero);
    }

    /// <summary>The item's biggest solid collider, null with none on.</summary>
    static Collider SolidCollider(Item item)
    {
        Collider best = null;
        foreach (var col in item.GetComponentsInChildren<Collider>())
        {
            if (
                col.enabled
                && !col.isTrigger
                && (best == null || col.bounds.size.sqrMagnitude > best.bounds.size.sqrMagnitude)
            )
                best = col;
        }
        return best;
    }

    /// <summary>The world position of <paramref name="ch"/>'s body part nearest <paramref name="world"/>.</summary>
    static Vector3 NearestPartTo(Character ch, Vector3 world)
    {
        var best = ch.Center;
        float bestSq = float.MaxValue;
        if (ch.refs.ragdoll == null)
            return best;
        foreach (var part in ch.refs.ragdoll.partList)
        {
            if (part == null)
                continue;
            float sq = (part.transform.position - world).sqrMagnitude;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = part.transform.position;
            }
        }
        return best;
    }

    /// <summary>How long (s) an item may rest in the feed zone with no refusal: ten times the mouth dwell.</summary>
    const float MpSilentRest = 3f;

    /// <summary>How near (m) A's eye steps in to the host's mouth with an item that is no food: a bent arm's reach, the
    /// bodies clear of each other. At <see cref="MpFeedStepIn"/> they touched, and the item, brought up from the side, caught
    /// on the host's hip, shoulder or elbow (#112, #224: 0.25 to 0.83 m from the mouth in b60).</summary>
    const float MpOfferEye = 0.6f;

    /// <summary>Holds the item low ahead (<see cref="LowAhead"/>) and pointed at the host, as food held ahead is carried,
    /// and steps up to them with it: from there it goes up to the mouth from under the chin.</summary>
    IEnumerator OfferFromBelow(bool left, Character host)
    {
        HeadFrame(out var head, out _, out _);
        var mouth = VRRig.Instance.Origin.InverseTransformPoint(HostPart(host, BodypartType.Head));
        HoldTurn(left, HandLook(Flat(mouth - head), Vector3.up));
        yield return MoveTrack(left, LowAhead(left, OfferAhead), 0.5f);
        // Round what stands between the two: the bounded steps in alone stalled 0.98 and 1.17 m off (b62, r2). Not to where
        // the bodies meet, or the walk takes the host for something to go round.
        yield return MpWalkAround(HostCenter, 0.8f, 5f, 2);
        Face(HostPart(host, BodypartType.Head));
    }

    /// <summary>How far before a lower host's mouth (m, toward A) each of feed-refuse's tries from above ends its item's
    /// place, at <see cref="MouthTries.FirstHeight"/> under it.</summary>
    static readonly float[] MpAboveAheads = { 0f, 0.06f, 0.12f };

    /// <summary>How near (m) the item's place on the controller goes to the mouth's spot: there the hand stops, about where
    /// the host's head stops the item too (<see cref="MouthTries"/>).</summary>
    const float MpOfferStop = 0.15f;

    /// <summary>One frame of an item offered at <paramref name="mouth"/>: the item, not the hand, to the moving mouth, as
    /// feed does (MP run 24: chasing the gap kept a Frisbee at the mouth 0.4 s in all), at rest once its place on the
    /// controller (<paramref name="place"/>) is there, or back down while <paramref name="tries"/> draws back.</summary>
    /// <param name="back">Where the hand draws back to (tracking space); low ahead by default.</param>
    /// <param name="hold">How far from the eye the hand may go (m).</param>
    /// <param name="at">Where the item's place goes instead of the try's height over the mouth (world): the way down
    /// from above (<see cref="MouthTries.FromAbove"/>).</param>
    /// <param name="itemOut">The item itself is not in the zone yet: the hand goes on past <see cref="MpOfferStop"/> to
    /// its hold. Stopped there, the host's head kept a Compass 0.2-0.5 m off while its place sat in the zone, and the
    /// dwell refused it through that keep, once per approach, before the item came in (#112: c3u, and a quarter to two
    /// thirds of dummy runs). Gone on, its place 0.00-0.08 m from the mouth, the item came to 0.15-0.22 m.</param>
    void OfferStep(
        bool left,
        in HeldGrip grip,
        Vector3 mouth,
        float place,
        MouthTries tries,
        Vector3? back = null,
        float hold = MpFeedHold,
        bool itemOut = false,
        Vector3? at = null
    )
    {
        if (!tries.Back && place <= MpOfferStop && !itemOut)
            return;
        var rig = VRRig.Instance;
        var goal = tries.Back
            ? back ?? LowAhead(left, OfferAhead)
            : VRInput.HeadPosition
                + Vector3.ClampMagnitude(
                    rig.Origin.InverseTransformPoint(
                        (at ?? mouth + Vector3.up * tries.Height) - grip.World(rig, Script(left))
                    ) - VRInput.HeadPosition,
                    hold
                );
        // Under a throw's speed and slow enough for the weld: the item sweeps the line the hand takes.
        SetHand(
            left,
            tries.Back || Vector3.Distance(goal, Script(left).Position) > 0.1f
                ? HandScript
                    .Approach(Script(left).Position.N(), goal.N(), 0.8f, Time.unscaledDeltaTime)
                    .U()
                : goal
        );
    }

    /// <summary>How far (m) from the eye the hand goes with a blade across: to the side and low, 0.7 m off the eye but only
    /// half an arm from its shoulder.</summary>
    const float MpAcrossHold = 0.85f;

    /// <summary>The dagger's place gap (m) feed-dagger-dwell brings the hold in toward: inside the 0.22 m zone with room.</summary>
    const float DaggerPlaceAim = 0.18f;

    /// <summary>How fast (m/s) and how far at most (m) feed-dagger-dwell brings the hold in toward the mouth.</summary>
    const float DaggerInwardSpeed = 0.1f;

    const float DaggerInwardMost = 0.15f;

    /// <summary>How far (m) from the mouth A's eye may stand with a blade laid across: the fist, a third of a metre to the
    /// side and as much before the mouth, is <see cref="MpAcrossHold"/> from the eye there.</summary>
    const float MpAcrossReach = 1f;

    /// <summary>Turns the holding hand so the long item lies level across A's view, from the hand to the other side, its
    /// broad side upright and under the fist (<see cref="MouthTries.Across"/>). Read in the frame of the item's own solid collider,
    /// not the item's: the ritual dagger's idle animation leans the blade 19 degrees off its item, and the box about a
    /// leaning blade is twice as wide and three times as thick as the blade (b66, #224: half 0.41 x 0.33 m for 0.20 x 0.10),
    /// so the step held it 0.55 m before the mouth and 19 degrees off level.</summary>
    /// <param name="half">Half the box as it lies: along, toward the host, and up and down (m).</param>
    void LayAcross(bool left, Item item, out Vector3 half)
    {
        half = Vector3.zero;
        var solid = SolidCollider(item);
        var frame = solid != null ? solid.transform : item.transform;
        if (
            !PeakXR.Interact.ItemGrabShape.ColliderBox(
                item,
                frame.worldToLocalMatrix,
                out var min,
                out var max
            )
        )
            return;
        var size = Vector3.Scale((max - min).U(), frame.lossyScale) * 0.5f;
        int along =
            size.x >= size.y && size.x >= size.z ? 0
            : size.y >= size.z ? 1
            : 2;
        int a = (along + 1) % 3;
        int b = (along + 2) % 3;
        int tall = size[a] >= size[b] ? a : b;
        half = new Vector3(size[along], size[3 - along - tall], size[tall]);
        var origin = VRRig.Instance.Origin;
        Vector3 Axis(int i)
        {
            var axis = Vector3.zero;
            axis[i] = 1f;
            return origin.InverseTransformDirection(frame.rotation * axis);
        }
        HeadFrame(out _, out _, out var right);
        var length = Axis(along);
        var up = Axis(tall);
        // From the hand to the box's middle: the long way points off the hand, and the blade hangs under the fist, which
        // keeps the drawn one, pulled toward the grip, up by the chin.
        var toMiddle = origin.InverseTransformDirection(
            frame.TransformPoint(((min + max) * 0.5f).U())
                - origin.TransformPoint(Script(left).Position)
        );
        if (Vector3.Dot(length, toMiddle) < 0f)
            length = -length;
        if (Vector3.Dot(up, toMiddle) > 0f)
            up = -up;
        var turn =
            Quaternion.LookRotation(left ? right : -right, Vector3.up)
            * Quaternion.Inverse(Quaternion.LookRotation(length, up));
        HoldTurn(left, turn * Script(left).Rotation);
    }

    /// <summary>A world point brought within a player's reach of the eye (<see cref="MaxHandFromEye"/>): the hand is
    /// never sent past an arm, which B would reject as an implausible pose (MP run 21).</summary>
    static Vector3 CapToReach(Vector3 world)
    {
        var eye = VRRig.Instance.Head.position;
        return eye + Vector3.ClampMagnitude(world - eye, MaxHandFromEye * 0.97f);
    }

    /// <summary>How near (m, level) a step in aims A's middle to the host's. The bodies meet at about 0.75 m (no closer in
    /// any of b62's twenty feed checkpoints), where a walk to 0.65 m with its 0.1 m stop ends. Aimed at 0.35 m, inside the host, the walk slid A round them to get there:
    /// in r2 A turned a full circle and ended with its eye 0.98 and 1.17 m from the mouth, farther than it began.</summary>
    const float MpBodiesMeet = 0.65f;

    /// <summary>How close (m) the feed steps step in to the host's mouth from A's eye: from <see cref="MpFeedHold"/>
    /// the capped hand left the held item about 0.3 m short of the mouth (MP run 35).</summary>
    const float MpFeedStepIn = 0.4f;

    /// <summary>How many steps in at most. Against the host's body the view ends a step 0.2-0.3 m behind A's, so each one
    /// brings the eye only part of the way: after three it stood 0.72 and 1.04 m from the mouth in b66, and neither the
    /// dagger nor the food reached it.</summary>
    const int MpStepsIn = 6;

    /// <summary>How far (m) from the eye the host's mouth may be for the hold: the hand held out <see cref="MpFeedHold"/>
    /// and the feed zone around the item (<see cref="Social.SocialHands.FeedRadius"/>). The item reaches past the hand
    /// too, so this is the near edge of the real reach (MP run 16, #106: the 0.6 m gate gave up at 0.61 m and the host
    /// was fed by the same hold 3.7 s later).</summary>
    const float MpFeedReach = MpFeedHold + Social.SocialHands.FeedRadius;

    /// <summary>Steps in (up to <see cref="MpStepsIn"/> bounded steps) until the host's mouth is within <paramref name="eyeStep"/> of A's
    /// eye and the hand that puts the held item on it (the item's offset from the controller taken off the mouth) is
    /// within <see cref="MpFeedHold"/>, so the item is held out on a bent arm rather than at full stretch.</summary>
    /// <param name="eyeStep">How near (m) A's eye goes, as far as the bodies let it (<see cref="MpBodiesMeet"/>).</param>
    IEnumerator MpStepToMouth(Character host, float eyeStep = MpFeedStepIn)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        float startEye = Vector3.Distance(rig.Head.position, HostPart(host, BodypartType.Head));
        var startAt = c.Center;
        float startRise = HostPart(host, BodypartType.Head).y - rig.Head.position.y;
        float eyeBefore = float.PositiveInfinity;
        var stepFrom = startAt;
        mouthStepNote = F(
            $"no step-in needed (eye {startEye:0.00} m from the mouth, the mouth {startRise:+0.00;-0.00} m from the eye's height)"
        );
        for (int i = 0; i < MpStepsIn; i++)
        {
            // The step moves the body and the reach is the eye's: the body comes under the eye before either is read
            // (#119: with the eye 0.7 m behind it, the body met the host's and the eye stayed 1.24 m from the mouth).
            yield return WaitStanceQuiet();
            var mouth = HostPart(host, BodypartType.Head);
            var held = HeldItem();
            var hand = Script(LocalHold.ItemInLeftHand);
            var handAt =
                held != null ? mouth - HeldGrip.Of(rig, hand, held).World(rig, hand) : mouth;
            float eyeNow = Vector3.Distance(rig.Head.position, mouth);
            // From the first step-in, one that brings the eye no nearer ends the walk: against the host's body pushing
            // on only slides A round them (b66: 0.89 to 1.06 m over six steps, 68 degrees off their front); with a host
            // lower on the slope three step-ins took the eye from 0.64 to 1.19 m (#112, c1). One that took it farther
            // walks back to where the step began, the best spot so far.
            if (eyeNow > eyeBefore - 0.03f)
            {
                // Near enough for the hold it stays: c3g walked back from 0.54 m to 1.49 m.
                bool back = eyeNow > eyeBefore + 0.03f && eyeNow > MpFeedHold;
                if (back)
                {
                    yield return MpStepWalk(stepFrom);
                    yield return EyeOverBody();
                    Face(HostPart(host, BodypartType.Head));
                    yield return WaitStanceQuiet();
                }
                mouthStepNote += F(
                    $"; step-in {i} gained nothing (the eye {eyeBefore:0.00} to {eyeNow:0.00} m), {(back ? F($"walked back, the eye now {Vector3.Distance(rig.Head.position, HostPart(host, BodypartType.Head)):0.00} m off the mouth") : "stopped there")}"
                );
                yield break;
            }
            eyeBefore = eyeNow;
            // Near enough, wherever the item hangs on the hand: the bodies meet here, and a step more only pushed A back out
            // (b66: from 0.51 to 0.86 m, with the Compass 0.35 m off the controller).
            if (eyeNow <= eyeStep)
                yield break;
            float over = Mathf.Max(
                eyeNow - eyeStep,
                Vector3.Distance(rig.Head.position, handAt) - MpFeedHold
            );
            if (over <= 0f)
                yield break;
            var toward = mouth - c.Center;
            toward.y = 0f;
            float step = over + 0.1f;
            var to =
                c.Center
                + toward.normalized
                    * Mathf.Min(step, Mathf.Max(0f, toward.magnitude - MpBodiesMeet));
            stepFrom = c.Center;
            yield return MpStepWalk(to);
            yield return EyeOverBody();
            Face(mouth);
            yield return Wait(0.3f);
            var mouthNow = HostPart(host, BodypartType.Head);
            mouthStepNote = F(
                $"{i + 1} step-in(s) moved A {FlatDistance(c.Center, startAt):0.00} m, the eye from {startEye:0.00} to {Vector3.Distance(rig.Head.position, mouthNow):0.00} m off the mouth, the mouth from {startRise:+0.00;-0.00} to {mouthNow.y - rig.Head.position.y:+0.00;-0.00} m off the eye's height (last aimed {FlatDistance(c.Center, to):0.00} m short, the view {RigDriver.HeadOffBodyDebt:0.00} m off the body)"
            );
        }
        yield return WaitStanceQuiet();
        // The loop judges each step-in at the top of the next one: judge the last here, and walk a worse one back.
        float eyeLast = Vector3.Distance(rig.Head.position, HostPart(host, BodypartType.Head));
        if (eyeLast > eyeBefore + 0.03f && eyeLast > MpFeedHold)
        {
            yield return MpStepWalk(stepFrom);
            yield return EyeOverBody();
            Face(HostPart(host, BodypartType.Head));
            yield return WaitStanceQuiet();
            mouthStepNote += F(
                $"; step-in {MpStepsIn} gained nothing (the eye {eyeBefore:0.00} to {eyeLast:0.00} m), walked back, the eye now {Vector3.Distance(rig.Head.position, HostPart(host, BodypartType.Head)):0.00} m off the mouth"
            );
        }
    }

    /// <summary>A few tenths of a metre toward <paramref name="to"/> as a player takes them: the stick a little way that way,
    /// the view staying on the host, let go in time for the body to coast onto the spot. <see cref="WalkTo"/> turned A
    /// round for a step back and held the stick full to the stop: asked for 0.2-0.4 m, A went 0.5-1.4 m, in and out past the
    /// band three times, and ended 1.49 and 1.88 m from the mouth (two-client rounds c3g and c1g, #119).</summary>
    IEnumerator MpStepWalk(Vector3 to)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        bool hand = !VRInput.LeftHanded;
        var from = c.Center;
        var way = Flat(to - from);
        var last = from;
        float speed = 0f;
        float stalled = 0f;
        for (float end = Now + 3f; Now < end && stalled < 1f; )
        {
            float dt = Mathf.Max(Time.unscaledDeltaTime, 0.001f);
            speed = Mathf.Lerp(speed, Vector3.Dot(c.Center - last, way) / dt, 0.5f);
            last = c.Center;
            float left = Vector3.Dot(to - c.Center, way);
            if (left <= 0.05f)
                break;
            bool push = left > speed * StepCoast;
            stalled = push && speed < 0.1f ? stalled + dt : 0f;
            var local = Quaternion.Inverse(Quaternion.LookRotation(Flat(rig.Head.forward))) * way;
            // Harder when the body does not start: a slope, or the host in the way.
            Script(hand).Stick = push
                ? new Vector2(local.x, local.z) * Mathf.Lerp(StepStick, 1f, stalled)
                : Vector2.zero;
            yield return null;
        }
        Script(hand).Stick = Vector2.zero;
        yield return Wait(0.3f);
        Plugin.Log.LogInfo(
            F(
                $"[mptest] step walk: asked {FlatDistance(from, to):0.00} m, moved {Vector3.Dot(c.Center - from, way):0.00} m{(stalled >= 1f ? ", held up" : "")}"
            )
        );
    }

    /// <summary>How far the stick goes for a short step, and for how long (s) at its speed the body coasts on after.</summary>
    const float StepStick = 0.5f,
        StepCoast = 0.25f;

    /// <summary>How far (m) A's eye stands from the host's mouth for the squeeze beside it: the hand at its full
    /// <see cref="MpFeedHold"/> stops 0.4 m short, so only the hand brings the food to the band (#119).</summary>
    const float MpSqueezeEye = 1f;

    /// <summary>How long (s) the food rests in the band waiting for the ring: the mouth dwell, a stance push and its
    /// settle.</summary>
    const float MpRingWait = 2f;

    /// <summary>How long (s) the hand gets to bring the food to the band from the carry, from each stance.</summary>
    const float MpBandBudget = 8f;

    /// <summary>Backs A off (up to three bounded walks) until its eye is <see cref="MpSqueezeEye"/> from the host's mouth
    /// on the level, then faces the host: the fetch often ends at the host's feet. A wall behind A leaves it nearer; the
    /// hand still stops at the band.</summary>
    IEnumerator MpStandOff(Character host)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        for (int i = 0; i < 3; i++)
        {
            Face(HostPart(host, BodypartType.Head));
            yield return Wait(0.3f);
            var away = rig.Head.position - HostPart(host, BodypartType.Head);
            away.y = 0f;
            float near = MpSqueezeEye - away.magnitude;
            if (near <= 0f)
                yield break;
            var to = c.Center + away.normalized * (near + 0.1f);
            yield return MpWalkBounded(() => to, 0.1f, 3f);
        }
        Face(HostPart(host, BodypartType.Head));
        yield return Wait(0.3f);
    }

    /// <summary>What the last <see cref="MpStepToMouth"/> did, for a reach failure's note.</summary>
    string mouthStepNote = "";

    /// <summary>
    /// Walks A round the host's head to their front before a feed: food feeds a friend only from
    /// <see cref="FeedZone.FrontDegrees"/> ahead of their face (#119). Up to four arc steps of at most 45 degrees at A's
    /// level distance (at least 1 m), each followed by a face-the-host and a fresh reading of A's eye, stop once the eye
    /// is within <see cref="MpFrontGoal"/>. B turns its look only at checkpoints (tools/MpObserver/Observer.cs:645-661),
    /// so its front holds still for the step. SKIP when the last reading is still past the cone.
    /// </summary>
    IEnumerator MpToHostFront(Character host)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        for (int walks = 0; ; walks++)
        {
            var head = HostPart(host, BodypartType.Head);
            Face(head);
            yield return Wait(0.3f);
            float off = Social.SocialHands.OffFront(host, rig.Head.position);
            mpFrontNote = F($"A {off:0} deg off the host's front");
            if (off <= MpFrontGoal || walks >= 4)
            {
                if (off > FeedZone.FrontDegrees)
                    SetupSkip("could not stand in front of the host: " + mpFrontNote);
                yield break;
            }
            var from = c.Center - head;
            from.y = 0f;
            var bearing = Vector3.RotateTowards(
                Flat(from),
                Flat(host.data.lookDirection_Flat),
                45f * Mathf.Deg2Rad,
                0f
            );
            var to = head + bearing * Mathf.Max(from.magnitude, 1f);
            to.y = c.Center.y;
            yield return MpWalkBounded(() => to, 0.1f, 3f);
        }
    }

    /// <summary>
    /// <see cref="MpStepToMouth"/>, with A's angle read again after it: stepping in, A's body can slide round the
    /// host's (#119, b60: 25 degrees off their front before the step-ins, 119 after, where no feed is right). Off the
    /// front, A goes back round and steps in again, up to twice; SKIP when the last step-in still leaves A past the cone.
    /// A feed that started meanwhile ends it: the caller judges that.
    /// </summary>
    IEnumerator MpStepInFront(Character host, float eyeStep = MpFeedStepIn)
    {
        var c = Character.localCharacter;
        var held = HeldItem();
        float consumedBefore = c.data.lastConsumedItem;
        for (int again = 0; ; again++)
        {
            yield return MpStepToMouth(host, eyeStep);
            float off = Social.SocialHands.OffFront(host, VRRig.Instance.Head.position);
            mpFrontNote = F(
                $"A {off:0} deg off the host's front after the step-in ({again} times back round)"
            );
            if (
                off <= MpFrontGoal
                || c.data.lastConsumedItem != consumedBefore
                || (held != null && held.isUsingSecondary)
            )
                yield break;
            if (again >= 2)
            {
                if (off > FeedZone.FrontDegrees)
                    SetupSkip("could not stay in front of the host: " + mpFrontNote);
                yield break;
            }
            yield return MpToHostFront(host);
            if (!stepOk || stepSkip != null)
                yield break;
        }
    }

    /// <summary><see cref="MpStepInFront"/>, again up to twice while A's eye is beyond the hold's reach of the host's mouth
    /// (<see cref="MpFeedReach"/>); <see cref="mpReach"/> is where it ended. A step-in that ended 1.43 m and 1.77 m off left
    /// the hand short of everything the step measures (c3r2, c1g).</summary>
    IEnumerator MpIntoReach(Character host)
    {
        var c = Character.localCharacter;
        var held = HeldItem();
        float consumedBefore = c.data.lastConsumedItem;
        for (int go = 0; ; go++)
        {
            yield return MpStepInFront(host);
            mpReach = Vector3.Distance(
                VRRig.Instance.Head.position,
                HostPart(host, BodypartType.Head)
            );
            Plugin.Log.LogInfo(
                F(
                    $"[mptest] step-in {go + 1}: A's eye {mpReach:0.00} m from the host's mouth: {mouthStepNote}"
                )
            );
            if (
                !stepOk
                || stepSkip != null
                || mpReach <= MpFeedReach
                || go == 2
                || c.data.lastConsumedItem != consumedBefore
                || (held != null && held.isUsingSecondary)
            )
                yield break;
        }
    }

    /// <summary>A's eye from the host's mouth (m) after the last <see cref="MpIntoReach"/>.</summary>
    float mpReach;

    /// <summary>How near (degrees) the host's front <see cref="MpToHostFront"/> aims A's eye. The walk steers A's mass
    /// centre while the eye is judged, so the goal sits well inside <see cref="FeedZone.FrontDegrees"/>.</summary>
    const float MpFrontGoal = 35f;

    /// <summary>The last <see cref="MpToHostFront"/> or <see cref="MpStepInFront"/> reading, for the feed steps' notes.</summary>
    string mpFrontNote = "";

    /// <summary>
    /// feed-bag-aside (#119): A stands in front of the host with the look on them, but the bag hangs on their shoulder. The
    /// hand goes out beside their head first and then in to the mouth, so their body keeps the bag there, as chance did in
    /// b66 (the bag 72 to 112 degrees round, A 5 to 23). It must feed: where the player offers it counts. SKIP when the bag
    /// swung to their front before the feed, on either side.
    /// </summary>
    IEnumerator FeedBagAside()
    {
        // A bag that swings to their front feeds there, rightly, and shows nothing about one that hangs aside (30 of 108
        // dummy runs): fresh food then, and their other side first.
        var swung = new List<string>();
        for (int go = 0; go < BagAsideGoes; go++)
        {
            bagSwung = null;
            yield return BagAsideOnce(go % 2 == 0 ? 1f : -1f);
            if (bagSwung == null)
            {
                if (swung.Count > 0 && stepNote != null)
                    stepNote +=
                        $" (after the bag swung to their front {swung.Count} time(s): {string.Join(" | ", swung)})";
                yield break;
            }
            swung.Add(bagSwung);
            Plugin.Log.LogInfo(
                "[mptest] feed-bag-aside: the bag swung to their front: " + bagSwung
            );
        }
        SetupSkip("the bag swung to their front before the feed: " + string.Join(" | ", swung));
    }

    /// <summary>How many foods feed-bag-aside gives before it skips.</summary>
    const int BagAsideGoes = 3;

    /// <summary>How far (deg) round the host's front feed-bag-aside stands at least.</summary>
    const float BagAsideStand = 32f;

    /// <summary>How far (m) to the bag's side of the mouth its place comes to rest: well inside the 0.22 m that counts as at
    /// the mouth. Put on the mouth itself, with A straight in front, it drew the bag round to 46-51 degrees, three foods in a
    /// row (1.10).</summary>
    const float BagAsideIn = 0.12f;

    /// <summary>Set when the last <see cref="BagAsideOnce"/> fed with the bag at their front, which proves nothing.</summary>
    string bagSwung;

    IEnumerator BagAsideOnce(float firstSide)
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return FetchFood(i => IsFood(i) && i.canUseOnFriend);
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        cpItemId = item.itemID;
        bool left = LocalHold.ItemInLeftHand;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        float consumedBefore = c.data.lastConsumedItem;
        yield return CarryFoodBack(left);
        yield return WalkTo(HostCenter, MpSqueezeEye + 0.3f, true);
        if (!stepOk)
            yield break;
        var host = Host();
        yield return MpToHostFront(host);
        if (!stepOk || stepSkip != null)
            yield break;
        // A little round, on the side A came from: straight in front the hand draws the bag round their head to A, and it
        // hung aside in 7 of 25 dummy feeds with A within 15 degrees of their front, in 72 of 77 from 30 on. Not past
        // MpFrontGoal, where the step-in walks back round.
        var face = HostPart(host, BodypartType.Head);
        var lookFlat = Flat(host.data.lookDirection_Flat);
        if (Social.SocialHands.OffFront(host, rig.Head.position) < BagAsideStand - 5f)
        {
            var across = Vector3.Cross(Vector3.up, lookFlat);
            float turn =
                Vector3.Dot(rig.Head.position - face, across) < 0f ? -BagAsideStand : BagAsideStand;
            var stand =
                face
                + Quaternion.Euler(0f, turn, 0f)
                    * lookFlat
                    * Mathf.Max(FlatDistance(c.Center, face), 1f);
            stand.y = c.Center.y;
            yield return MpStepWalk(stand);
            Face(HostPart(host, BodypartType.Head));
            yield return Wait(0.3f);
        }
        // In reach of their mouth, as feed's hold is: else the hand never brings the bag's place to the mouth (c3r2).
        yield return MpIntoReach(host);
        if (!stepOk || stepSkip != null)
            yield break;
        string reachNote = F(
            $"A's eye {mpReach:0.00} m from the host's mouth after the step-in: {mouthStepNote}"
        );
        if (mpReach > MpFeedReach)
        {
            Fail("not in reach of the host's mouth: " + reachNote);
            yield break;
        }
        // The side A stands toward first: the bag is drawn round their head to A's line, which keeps it farther aside there.
        var line = Vector3.Cross(Vector3.up, Flat(host.data.lookDirection_Flat));
        if (Vector3.Dot(rig.Head.position - HostPart(host, BodypartType.Head), line) < 0f)
            firstSide = -firstSide;
        var tried = new List<string>();
        for (int way = 0; way < 2; way++)
        {
            float side = way == 0 ? firstSide : -firstSide;
            Face(HostPart(host, BodypartType.Head));
            LookAtPoint(HostPart(host, BodypartType.Head));
            yield return HoldingHandSettled();
            var grip = HeldGrip.Of(rig, Script(left), item);
            // Out beside their head, then in: from A's side of it, beside it, at it.
            float most = 0f;
            float rested = 0f;
            float started = float.NaN;
            float feeder = 0f;
            for (float t0 = Now; Now - t0 < 5f; )
            {
                if (c.data.lastConsumedItem != consumedBefore || item == null || HeldItem() != item)
                    break;
                var mouth = HostPart(host, BodypartType.Head);
                var look = Flat(host.data.lookDirection_Flat);
                var beside = Vector3.Cross(Vector3.up, look) * side;
                float t = Now - t0;
                var goal =
                    t < 0.8f ? mouth + beside * 0.6f + look * 0.25f
                    : t < 1.4f ? mouth + beside * 0.55f
                    : mouth + beside * BagAsideIn;
                SetHand(
                    left,
                    HandScript
                        .Approach(
                            Script(left).Position.N(),
                            rig.Origin.InverseTransformPoint(
                                    CapToReach(goal - grip.World(rig, Script(left)))
                                )
                                .N(),
                            1.5f,
                            Time.unscaledDeltaTime
                        )
                        .U()
                );
                float off = Social.SocialHands.OffFront(host, item.Center());
                feeder = Social.SocialHands.OffFront(host, HostPart(c, BodypartType.Head));
                if (float.IsNaN(started) && item.isUsingSecondary)
                    started = off;
                if (
                    t >= 1.4f
                    && Social.SocialHands.FeedPlaceGap(item, mouth) <= HandOver.PlaceRadius
                )
                {
                    most = Mathf.Max(most, off);
                    rested = off > FeedZone.FrontDegrees ? rested + Time.unscaledDeltaTime : 0f;
                }
                yield return null;
            }
            bool fed = c.data.lastConsumedItem != consumedBefore;
            tried.Add(
                F(
                    $"from their {(side > 0f ? "right" : "left")}: the bag {(float.IsNaN(started) ? F($"up to {most:0}") : F($"{started:0}"))} deg off their front{(float.IsNaN(started) ? "" : " as the feed began")}, A {feeder:0}, {rested:0.0} s at rest with it aside"
                )
            );
            string note = string.Join("; ", tried);
            if (fed && started > FeedZone.FrontDegrees && feeder <= FeedZone.FrontDegrees)
            {
                stepNote = "fed with the bag aside, " + note;
                yield break;
            }
            if (fed)
            {
                bagSwung = note;
                // The friend's Consume empties the hand a moment later.
                yield return WaitFor(() => HeldItem() != item, 2f);
                yield break;
            }
            if (rested >= 1.5f && feeder <= FeedZone.FrontDegrees)
            {
                Fail("no feed with A in front and the hand at their mouth: " + note);
                yield break;
            }
            yield return CarryFoodBack(left);
        }
        SetupSkip("the bag never stayed aside: " + string.Join("; ", tried) + "; " + reachNote);
    }

    /// <summary>How far round the host's front (degrees) feed-side stands: behind their shoulder, where nothing feeds
    /// (<see cref="FeedZone.FeederDegrees"/>).</summary>
    const float MpSideDegrees = 110f;

    /// <summary>How far past <see cref="FeedZone.FeederDegrees"/> feed-side's stand must start: A's angle falls as the
    /// hand comes up and the look settles (97 at the stand, 90 or less at the rest on rig 2 at 1.10, which is their front).</summary>
    const float MpSideMargin = 15f;

    /// <summary>
    /// feed-side (#119): food held to the host's mouth from behind their shoulder, at rest with the look on them, trigger up.
    /// It never feeds, and WrongAngle comes once in 3 s there, never nothing and never over and over.
    /// </summary>
    IEnumerator FeedFromSide()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return FetchFood(i => IsFood(i) && i.canUseOnFriend);
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        cpItemId = item.itemID;
        bool left = LocalHold.ItemInLeftHand;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        float consumedBefore = c.data.lastConsumedItem;
        yield return CarryFoodBack(left);
        var host = Host();
        float stands = 0f;
        for (int tries = 0; tries < 3; tries++)
        {
            // The nearer shoulder, round them and not through.
            var look = Flat(host.data.lookDirection_Flat);
            var from = Flat(c.Center - host.Center);
            float sign = Mathf.Sign(Vector3.SignedAngle(look, from, Vector3.up));
            var spot = Quaternion.Euler(0f, sign * MpSideDegrees, 0f) * look;
            yield return MpWalkAround(() => host.Center + spot * 1f, 0.2f, 5f, 2);
            Face(HostPart(host, BodypartType.Head));
            yield return Wait(0.3f);
            yield return MpStepToMouth(host);
            stands = Social.SocialHands.OffFront(host, HostPart(c, BodypartType.Head));
            if (stands > FeedZone.FeederDegrees + MpSideMargin)
                break;
        }
        if (stands <= FeedZone.FeederDegrees + MpSideMargin)
        {
            SetupSkip(F($"could not stand at their shoulder: A {stands:0} deg off their front"));
            yield break;
        }
        Face(HostPart(host, BodypartType.Head));
        LookAtPoint(HostPart(host, BodypartType.Head));
        yield return HoldingHandSettled();
        var grip = HeldGrip.Of(rig, Script(left), item);
        // Raised in front of A's own face first, then in from a little under the mouth (MouthTries): carried straight up
        // from the hip at the mouth itself, the food met the host's shoulder and head and stayed 0.23-0.54 m from the
        // mouth, kept by their body, so the zone never counted it and no WrongAngle came (1.10 dummy runs,
        // S_Shoulder_R/Arm_R).
        var mouthAt = HostPart(host, BodypartType.Head);
        var raise = rig.Head.position + Flat(mouthAt - rig.Head.position) * OwnFaceAhead;
        raise.y = mouthAt.y - MouthTries.UnderFrom;
        yield return MoveTrack(
            left,
            rig.Origin.InverseTransformPoint(raise - grip.World(rig, Script(left))),
            0.4f
        );
        Affordance.ResetGate();
        var gates = Social.SocialHands.Instance.offFrontGates;
        Array.Clear(gates, 0, gates.Length);
        float mark = CueMark();
        float said = mark;
        int cues = 0;
        float rested = 0f;
        float least = stands;
        bool used = false;
        for (float end = Now + 8f; Now < end && rested < 3f && HeldItem() == item; )
        {
            var mouth = HostPart(host, BodypartType.Head);
            SetHand(
                left,
                HandScript
                    .Approach(
                        Script(left).Position.N(),
                        rig.Origin.InverseTransformPoint(
                                CapToReach(
                                    mouth
                                        + Vector3.down * MouthTries.UnderFrom
                                        - grip.World(rig, Script(left))
                                )
                            )
                            .N(),
                        1f,
                        Time.unscaledDeltaTime
                    )
                    .U()
            );
            if (Social.SocialHands.FeedPlaceGap(item, mouth) <= HandOver.PlaceRadius)
                rested += Time.unscaledDeltaTime;
            least = Mathf.Min(
                least,
                Social.SocialHands.OffFront(host, HostPart(c, BodypartType.Head))
            );
            used |= item.isUsingSecondary;
            var cue = CueLog.Capture.Hand(left);
            if (cue.Reason == DenyReason.WrongAngle && cue.ReasonAt > said)
            {
                said = cue.ReasonAt;
                cues++;
            }
            yield return null;
        }
        string seen = F(
            $"A {stands:0} deg off their front ({least:0} at least), the hand {rested:0.0} s at their mouth, WrongAngle {cues} time(s); a try for {gates[0]:0.0} s, else hand moving {gates[1]:0.0}, a player moving {gates[2]:0.0}, place off {gates[3]:0.0}, not looking {gates[4]:0.0}, a pack's wheel {gates[5]:0.0}"
        );
        // Round to their front the rest feeds, as it should: the setup failed, not the product.
        if (least <= FeedZone.FeederDegrees)
            SetupSkip("A came round to their front during the rest: " + seen);
        else if (used || c.data.lastConsumedItem != consumedBefore)
            Fail("a use-on-friend from behind their shoulder: " + seen);
        else if (rested < 1.5f)
            SetupSkip("the hand never rested at their mouth: " + seen);
        else if (cues == 1)
            stepNote = "refused once, no feed: " + seen;
        else
            Fail("the rest must be refused once: " + seen);
        yield return CarryFoodBack(left);
        // Let go before the checkpoint: its hand check steps A back round to the host's front, where the food feeds (b66 f4).
        yield return MpDropHeld();
    }

    /// <summary>A held item's centre in the frame of the scripted controller holding it (clamped to 0.6 m).</summary>
    readonly struct HeldGrip
    {
        readonly Vector3 local;

        HeldGrip(Vector3 local) => this.local = local;

        public static HeldGrip Of(VRRig rig, HandState hand, Item item)
        {
            var rot = rig.Origin.rotation * hand.Rotation;
            var ctrl = rig.Origin.TransformPoint(hand.Position);
            // The item at its place on the controller, not where it is now: its lag or a friend's body would aim the
            // hand that far off (#112: 0.48 m on a Compass 0.1 s after the carry back, the hand driven onto A's own belt).
            var center = item.Center();
            var driver = AvatarPoseDriver.Of(Character.localCharacter);
            if (driver != null && driver.HeldItemGap >= 0f)
                center += driver.HeldItemPlace - item.rig.position;
            var off = Quaternion.Inverse(rot) * (center - ctrl);
            // Up to 0.6 m: a lollipop held by its stick has its centre well past 0.3 m (MP run 27).
            return new HeldGrip(Vector3.ClampMagnitude(off, 0.6f));
        }

        /// <summary>World offset from the controller to the item for the controller's pose now.</summary>
        public Vector3 World(VRRig rig, HandState hand) =>
            rig.Origin.rotation * hand.Rotation * local;

        /// <summary>How far the item's centre sits from the controller (m).</summary>
        public float Length => local.magnitude;
    }

    /// <summary>
    /// A ground item a player can walk up to and pick up (<see cref="SelfTestChecks.FetchReachable"/>): the terrain under
    /// it, whether that is a bush, and how far over it the item's centre sits. <paramref name="spawnedHere"/>: the step
    /// spawned this item itself, so its centre's height is its own length (#224: the upright ritual dagger).
    /// </summary>
    static bool OnReachableGround(Item item, bool spawnedHere = false)
    {
        if (item == null)
            return false;
        var at = item.Center();
        if (!Terrain(at + Vector3.up * 0.5f, Vector3.down, 3f, out var ground))
            return false;
        return SelfTestChecks.FetchReachable(
            Vector3.Angle(ground.normal, Vector3.up),
            at.y - ground.point.y,
            ground.collider.GetComponentInParent<BerryBush>() != null
                || ground.collider.name.Contains("bush", StringComparison.OrdinalIgnoreCase),
            spawnedHere
        );
    }

    /// <summary>Where a ground item lies, for a failed pickup's note: the terrain under it (its collider, tilt from
    /// level, how far the item's centre sits above it, negative when sunk in), and the item's own state.</summary>
    static string GroundNote(Item item)
    {
        if (item == null)
            return "item gone";
        var at = item.Center();
        var state = $"{item.itemState}, kinematic {(item.rig != null && item.rig.isKinematic)}";
        if (!Terrain(at + Vector3.up * 0.5f, Vector3.down, 3f, out var ground))
            return $"no terrain within 2.5 m under it ({state})";
        return F(
            $"lies on {ground.collider.name}, {Vector3.Angle(ground.normal, Vector3.up):0} deg slope, centre {at.y - ground.point.y:0.00} m above it ({state})"
        );
    }

    /// <summary>Taps the drop button (<c>InteractConfig.DropButton</c>, DominantSecondary by default).</summary>
    IEnumerator TapDrop()
    {
        bool hand = VRInput.LeftHanded;
        Script(hand).Secondary = true;
        yield return Wait(0.12f);
        Script(hand).Secondary = false;
        yield return null;
    }

    /// <summary>Presses drop (the VR button, as a player does) until the hands are empty, three tries of 2 s at most: one
    /// press can land while the item is busy (a wheel closing, a weld rejoining) and do nothing.</summary>
    IEnumerator MpDropHeld()
    {
        for (int i = 0; i < 3 && HeldItem() != null; i++)
        {
            yield return TapDrop();
            yield return WaitFor(() => HeldItem() == null, 2f);
        }
    }

    /// <summary>Drops what is in hand and opens both grips, so a grip an earlier step left closed (a two-hand hold,
    /// a grab) does not start this one already closed.</summary>
    IEnumerator FreeHands()
    {
        yield return MpDropHeld();
        if (HeldItem() != null)
        {
            Fail("could not drop " + HeldItem().name + " to free the hands");
            yield break;
        }
        scriptLeft.Grip = scriptRight.Grip = 0f;
        yield return Wait(0.5f);
    }

    /// <summary>Both hands back to the rest pose with nothing pressed; the grips stay as they are.</summary>
    IEnumerator MpRest()
    {
        Calm(ref scriptLeft);
        Calm(ref scriptRight);
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(true, Rest(head, forward, -right).Position, 0.3f);
        yield return MoveTrack(false, Rest(head, forward, right).Position, 0.3f);
    }

    static IEnumerator Settle(Item item)
    {
        float still = 0f;
        float end = Now + 5f;
        while (item != null && Now < end && still < 0.3f)
        {
            float speed = item.rig != null ? item.rig.linearVelocity.magnitude : 0f;
            still = speed < 0.2f ? still + Time.unscaledDeltaTime : 0f;
            yield return null;
        }
    }

    // ---------------------------------------------------------------- world queries

    /// <summary>The other player: the first non-bot remote character whose owner carries the PeakXR handshake, else the
    /// first non-bot remote (Character.cs:133 AllCharacters). In a three-client run that is modded B, never vanilla C.</summary>
    static Character Host()
    {
        Character first = null;
        foreach (var c in Character.AllCharacters)
        {
            if (c == null || c.IsLocal || c.isBot)
                continue;
            if (c.photonView.Owner?.CustomProperties?[Handshake.Key] != null)
                return c;
            if (first == null)
                first = c;
        }
        return first;
    }

    static Vector3 HostCenter()
    {
        var host = Host();
        return host != null ? host.Center : Character.localCharacter.Center;
    }

    /// <summary>Food lowers Hunger when eaten (<see cref="StatusEffect"/>).</summary>
    static bool IsFood(Item item) =>
        StatusEffect(item, out var status, out float change)
        && status == CharacterAfflictions.STATUSTYPE.Hunger
        && change < 0f;

    /// <summary>A ground item the hand can take. A ground backpack opens its wheel instead (Backpack.cs:32-35), so it is
    /// never a generic grab target; vr.29 covers it.</summary>
    static bool Grabbable(Item item) =>
        item != null
        && item.itemState == ItemState.Ground
        && item is not Backpack
        // Nothing that floats away: a dropped balloon rose 230 m and the hand chased it, a pose B rejected as
        // implausible (MP run 21, pickup).
        && !item.TryGetComponent<Balloon>(out _)
        && (item.rig == null || item.rig.useGravity);

    static Item OnGround(Item item) => Grabbable(item) ? item : null;

    /// <summary>The nearest grabbable ground item (Item.cs:103 ALL_ITEMS, :286 itemState) within <see cref="NearItems"/> m.</summary>
    static Item NearestGround(Func<Item, bool> ok, Vector3? from = null, float range = NearItems)
    {
        var at = from ?? Character.localCharacter.Center;
        Item best = null;
        float bestSq = range * range;
        foreach (var item in Item.ALL_ITEMS)
        {
            if (!Grabbable(item) || !ok(item))
                continue;
            float sq = (item.Center() - at).sqrMagnitude;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = item;
            }
        }
        return best;
    }

    static int CountNear(bool food)
    {
        var at = Character.localCharacter.Center;
        int n = 0;
        foreach (var item in Item.ALL_ITEMS)
        {
            if (
                Grabbable(item)
                && IsFood(item) == food
                && (item.Center() - at).sqrMagnitude < NearItems * NearItems
            )
                n++;
        }
        return n;
    }

    /// <summary>Two foods (eat, feed) and one other item (grab, throw, holster).</summary>
    static bool EnoughItems() => CountNear(true) >= 2 && CountNear(false) >= 1;

    /// <summary>A case's enabled solid colliders; triggers widen its bounds (see <see cref="LidPoint"/>).</summary>
    static List<Collider> SolidColliders(Luggage lug)
    {
        var solid = new List<Collider>();
        foreach (var col in lug.GetComponentsInChildren<Collider>())
        {
            if (!col.isTrigger && col.enabled)
                solid.Add(col);
        }
        return solid;
    }

    /// <summary>The point of the <paramref name="solid"/> colliders' bounds nearest <paramref name="from"/>;
    /// <paramref name="fallback"/> when there are none (or all are gone).</summary>
    static Vector3 SolidPoint(List<Collider> solid, Vector3 fallback, Vector3 from)
    {
        var best = fallback;
        float bestSq = float.MaxValue;
        foreach (var col in solid)
        {
            if (col == null)
                continue;
            var p = col.bounds.ClosestPoint(from);
            float sq = (p - from).sqrMagnitude;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = p;
            }
        }
        return best;
    }

    static string ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// The social checkpoints (WP4), after <c>feed</c>. The host is a vanilla player A cannot steer, so each step
    /// reads the host's state and is SKIP when it does not fit (not passed out, no pack, not in trouble, no kick mode
    /// in the host's run). Everything A does goes through interact.social's grips and the game's own RPCs.
    /// </summary>
    IEnumerator MpSocialSteps()
    {
        yield return MpStep("feed-refuse", 150f, true, FeedRefuse());
        yield return MpStep("reach-deny", 40f, true, ReachDeny());
        yield return MpStep("reach-look", 75f, true, MpReachLook());
        yield return MpStep("reach", 50f, true, MpReach());
        yield return MpStep("vr.586-cannibal-hold", 60f, true, CannibalHoldStep());
        // The reach-out (#70, #451) from 3 m. Each step asks for its own web: the rest pose the hands take between steps is a
        // reach and frees a host left webbed.
        yield return MpStep("vr.421-reach-out-cone", 75f, true, MpReachOutCone());
        yield return MpStep("vr.422-reach-out-idle", 120f, true, MpReachOutIdle());
        // 160 s: the fetch, then the #149 pair (the Compass beside the reaching hand).
        yield return MpStep("vr.423-reach-out-hands-full", 160f, true, MpReachOutHandsFull());
        // #79's fist on an arm just drawn in; vr.424 re-webs B and walks out itself.
        yield return MpStep("vr.425-reach-out-grace-fist", 60f, true, MpReachOutGraceFist());
        yield return MpStep("vr.424-reach-out-far", 150f, true, MpReachOutFar());
        yield return HostWake();
        // 85 s: #406's two look cases add a pass-out, a walk to the body and two head pitches; the open palm a web.
        yield return MpStep("kick-mode", 85f, true, KickModeAsHost());
        // Off the lip of the look-down's step before carry.
        yield return WarpHome();
        yield return MpStep("carry", 90f, true, MpCarry());
        yield return HostWake();
        yield return MpStep("pack", MpPackBudget, true, MpPack());
        yield return MpStep("vr.330-pack-stash", MpPackBudget + 60f, true, MpPackStash());
        yield return MpStep(
            "vr.434-point-friend-pack",
            MpPackBudget + 2 * MpPackWalkSeconds + 30f,
            true,
            MpPointFriendPack()
        );
        // #407: B still wears its pack from the steps before; awake again for vr.592.
        yield return MpStep("carry-pack", 90f, true, MpCarryPack());
        yield return HostWake();
        yield return MpStep("vr.592-mp-pack-carry", 90f, true, MpPackCarry());
        yield return MpStep("vr.593-mp-pack-two-held", 90f, true, MpPackTwoHeld());
        // The later steps start with A's back empty, as before vr.592 (the shoulder anchor would take grips): dropped
        // by the game's own call, which B sees as an ordinary drop, after vr.593's window and its lag (mp-check's
        // LAG_TOL, 1 s), where a drop would fail it.
        yield return Wait(1.5f);
        Safe("mp.pack-off", MpPackOff);
        yield return MpStep("vr.317b-mp-jetpack-held", 90f, true, MpJetpackHeld());
        yield return MpStep("vr.673-mp-belt-order", 100f, true, MpBeltOrder());
        // After every step that fetches an item: the dropped dagger refuses a second hand and vr.423's fetch would take it (#224).
        yield return MpStep("feed-dagger-dwell", 120f, true, FeedDaggerDwell());
        yield return HostWake();
        yield return MpStep("pal-jump", 90f, true, PalJump());
        // A timed-out step is dropped without its finally: put the head back from the crouch dip.
        if (VRSession.Active && VRInput.TestOverride != null)
            VRInput.TestOverride = applyHands;
        // Its warp strands B on a face: after kick-mode, carry and pack, and after the crouch dip is put back.
        yield return MpStep("vr.420-reach-out-ledge", 120f, true, MpReachOutLedge());
        // Outside the step, so a timeout or SKIP still brings A back from a lip up to 60 m off.
        yield return WarpHome();
        yield return HostWake();
        yield return MpStep("campfire-far", 120f, true, CampfireFar());
        // The step warps A home itself; this one is for a step that timed out up there.
        yield return WarpHome();
        // Last: A passes out to spectate, then wakes.
        yield return MpStep("spectate", 40f, true, MpSpectate());
        yield return MpStep("save-untouched", 10f, false, SaveUntouched());
        Safe("mp.self-wake", () => Wake(Character.localCharacter));
    }

    int mpRequestId;

    enum AskResult
    {
        Ok,
        NotWritten,
        NoAnswer,
        Refused,
    }

    /// <summary>How the last <see cref="Ask"/> ended, and its note when it did not end <see cref="AskResult.Ok"/>.</summary>
    AskResult askResult;
    string askNote;

    /// <summary>The observer's note on the last request it did (an ok ack), for a step that reads B's answer.</summary>
    string askAckNote;

    /// <summary>The last <see cref="Ask"/> did not get an acked yes: its outcome is already on the step.</summary>
    bool AskFailed => askResult != AskResult.Ok;

    /// <summary>
    /// Asks the observer to do <paramref name="what"/> to its own character (<see cref="MpRequest"/>) and waits up to
    /// <paramref name="seconds"/> for its answer. A request not written or not answered is a harness failure, and so is
    /// a refusal, unless <paramref name="refusalSkips"/> says the refusal is the map's (no ground there): then the
    /// step SKIPs. With <paramref name="optional"/> none of that touches the verdict; it only logs. Callers test
    /// <see cref="AskFailed"/>. A non-zero <paramref name="dir"/> goes with the request as a level direction
    /// (spawn-item's side of A), and <paramref name="item"/> as the prefab to spawn (spawn-item). With
    /// <paramref name="afterWarp"/> false the dummy answers without waiting for its warp's end.
    /// </summary>
    IEnumerator Ask(
        string what,
        float seconds = 5f,
        Vector3 dir = default,
        string item = null,
        Vector3? from = null,
        bool refusalSkips = false,
        bool optional = false,
        bool afterWarp = true
    )
    {
        askResult = AskResult.Ok;
        askNote = null;
        askAckNote = null;
        if (DummyFriend.Active)
        {
            // B answers after its own warp ends; so does the dummy. An unregistered player body's warp waits up to 30
            // frames for a registration that never comes before it moves (Character.cs:1920-1928), and a start-climb
            // asked meanwhile finds no face; a second warp then restarts it (:1905-1909). 3 s covers 30 frames at 10 fps.
            if (afterWarp)
                yield return WaitFor(
                    () => DummyFriend.Body == null || !DummyFriend.Body.warping,
                    3f
                );
            string said = "the dummy is gone";
            bool ok;
            // Outside a step (HostWake) a throw would end the run: answered as refused, as the observer does.
            try
            {
                ok = DummyFriend.Body != null && DummyAnswer(what, dir, item, out said);
            }
            catch (Exception e)
            {
                ok = false;
                said = $"{e.GetType().Name}: {e.Message}";
            }
            if (!ok)
                AskOutcome(
                    AskResult.Refused,
                    $"the dummy refused {what}: {said}",
                    refusalSkips,
                    optional
                );
            yield break;
        }
        int id = ++mpRequestId;
        double asked = Unix;
        if (
            !SendRequest(
                item != null ? MpRequest.Line(id, what, asked, dir.x, dir.z, item)
                    : from is { } p ? MpRequest.Line(id, what, asked, dir.x, dir.z, p.x, p.y, p.z)
                    : dir == Vector3.zero ? MpRequest.Line(id, what, asked)
                    : MpRequest.Line(id, what, asked, dir.x, dir.z),
                out var error
            )
        )
        {
            AskOutcome(
                AskResult.NotWritten,
                $"request {what} not written: {error}",
                refusalSkips,
                optional
            );
            yield break;
        }
        var acks = Path.Combine(MpDirectory, MpRequest.AckFile);
        float end = Now + seconds;
        while (Now < end)
        {
            var text = ReadText(acks);
            if (text != null)
            {
                foreach (var line in text.Split('\n'))
                {
                    // An older ack with this id is the previous run's, left in a reused folder (#99).
                    if (
                        !MpRequest.TryReadAck(line, out int got, out bool ok)
                        || got != id
                        || !JsonLine.TryReadNumber(line, "t", out var at)
                        || at < asked
                    )
                        continue;
                    askAckNote = JsonLine.ReadString(line, "note");
                    if (!ok)
                        AskOutcome(
                            AskResult.Refused,
                            $"observer refused {what}: {JsonLine.ReadString(line, "note")}",
                            refusalSkips,
                            optional
                        );
                    yield break;
                }
            }
            yield return Wait(0.25f);
        }
        AskOutcome(
            AskResult.NoAnswer,
            $"observer did not answer {what} in {seconds:0} s",
            refusalSkips,
            optional
        );
    }

    /// <summary>
    /// Asks the observer to shoot A as it is now (<see cref="MpRequest.Shot"/>): B's screen, without turning B's look,
    /// and a witness pair of A's character. Returns at once; A's manifest gets a <c>peer</c> line naming the file B
    /// will write. Does nothing outside the MP script, and never fails the step.
    /// </summary>
    internal IEnumerator PeerShot(string tag)
    {
        if (MpDirectory == null || !EnsureShots())
            yield break;
        var (index, step) = ShotStep();
        int id = ++mpRequestId;
        bool sent = SendRequest(MpRequest.ShotLine(id, Unix, step, tag, index), out var error);
        var meta = ShotWriter.Meta(index, step, tag, "peer").Num("request", id);
        if (sent)
            shots.AppendLine(
                index,
                meta.Str("file", ShotManifest.ImageName("b-", index, step, tag, "peer"))
            );
        else
        {
            shots.AppendError(index, meta, "request not written: " + error);
            ShotProblem(true, $"peer shot {tag}: request not written: {error}");
        }
    }

    void AskOutcome(AskResult result, string note, bool refusalSkips, bool optional)
    {
        askResult = result;
        askNote = note;
        if (result == AskResult.Refused && refusalSkips)
            SetupSkip(note);
        else if (optional)
            Plugin.Log.LogWarning("[mptest] " + note);
        else
            Fail("harness: " + note);
    }

    /// <summary>Appends one line to the request file B polls; false with the reason when it cannot.</summary>
    static bool SendRequest(string line, out string error)
    {
        // Path.Combine(null, ...) throws ArgumentNullException, which the catch below misses.
        if (MpDirectory == null)
        {
            error = "no shared folder";
            return false;
        }
        try
        {
            File.AppendAllText(Path.Combine(MpDirectory, MpRequest.RequestFile), line + "\n");
            error = null;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = e.Message;
            return false;
        }
    }

    /// <summary>Between social steps: the host wakes and clears statuses (<see cref="MpRequest.Wake"/>); a missing
    /// answer only logs.</summary>
    IEnumerator HostWake()
    {
        var host = Host();
        if (
            host == null
            || !(host.data.passedOut || host.data.dead || host.refs.afflictions.isStruggling)
        )
            yield break;
        yield return Ask(MpRequest.Wake, optional: true);
        var end = Now + 6f;
        while (Now < end && (host.data.passedOut || host.refs.afflictions.isStruggling))
            yield return null;
    }

    /// <summary>The game's own wake for a character we own: statuses cleared, then the revive RPC
    /// (RPCA_ReviveAtPosition, Character.cs:1842) where it lies.</summary>
    static void Wake(Character c)
    {
        if (c == null || !(c.data.passedOut || c.data.dead))
            return;
        c.refs.afflictions.ClearAllStatus(excludeCurse: false, excludePetrify: false);
        c.refs.view.RPC("RPCA_ReviveAtPosition", RpcTarget.All, c.Center, false, -1);
    }

    static Vector3 HostPart(Character host, BodypartType type) =>
        host.refs.ragdoll != null && host.refs.ragdoll.partDict.TryGetValue(type, out var part)
            ? part.transform.position
            : host.Center;

    /// <summary>Walks up to the host, empty-handed, facing them.</summary>
    IEnumerator ToHost(float stop)
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        // The host can leave mid-step (MP run 15, #104: B quit at its time limit and Face threw on a null host).
        if (Host() == null)
        {
            SetupSkip("no host");
            yield break;
        }
        yield return WalkTo(HostCenter, stop, true);
        if (!stepOk)
            yield break;
        var host = Host();
        if (host == null)
        {
            SetupSkip("no host");
            yield break;
        }
        Face(host.Head);
        yield return Wait(0.3f);
    }

    /// <summary>Shoulder to fingertip of an adult arm (m), the brief's 0.6-0.75 m.</summary>
    const float MpShoulderReach = 0.75f;

    /// <summary>How far (m) past a real arm the <paramref name="left"/> hand must go to touch <paramref name="world"/>:
    /// from the shoulder (0.25 m under the head, 0.18 m to that side) less the grip's own pick radius
    /// (<see cref="SocialConfig.Reach"/>, SocialHands.Find); 0 or less is in reach.</summary>
    static float PastArm(bool left, Vector3 world)
    {
        // HeadFrame is tracking space; the target is world space (MP run 14: the two were mixed and every friend's hand
        // read 370 m past reach, skipping reach and reach-deny).
        HeadFrame(out var head, out _, out var right);
        var shoulder = head + Vector3.down * 0.25f + (left ? -right : right) * 0.18f;
        var target = VRRig.Instance.Origin.InverseTransformPoint(world);
        return Vector3.Distance(shoulder, target) - SocialConfig.Instance.Reach - MpShoulderReach;
    }

    /// <summary>Up to three steps in toward <paramref name="target"/> while it lies past a real arm's reach
    /// (<see cref="PastArm"/>), as the solo steps do; each goes the level distance that brings it within reach
    /// (<see cref="LevelStepIn"/>), bounded, then faces <paramref name="face"/>.</summary>
    IEnumerator StepInToReach(bool left, Func<Vector3> target, Func<Vector3> face)
    {
        var c = Character.localCharacter;
        for (int i = 0; i < 3 && PastArm(left, target()) > 0f; i++)
        {
            var toward = target() - c.Center;
            toward.y = 0f;
            float step = LevelStepIn(left, target()) + 0.1f;
            var to = c.Center + toward.normalized * Mathf.Min(step, toward.magnitude);
            yield return MpWalkBounded(() => to, 0.1f, 3f);
            Face(face());
            yield return Wait(0.3f);
        }
    }

    /// <summary>The level distance (m) to walk in so the shoulder comes within a real arm's reach of
    /// <paramref name="world"/>. Part of the gap can be height, which a level step closes only by its cosine (MP run
    /// 14, #100: two steps of the 3D excess left the host's pack 0.14 m past reach).</summary>
    static float LevelStepIn(bool left, Vector3 world)
    {
        ShoulderGap(left, world, out float level, out float up);
        float reach = SocialConfig.Instance.Reach + MpShoulderReach;
        return Mathf.Max(0f, level - Mathf.Sqrt(Mathf.Max(0f, reach * reach - up * up)));
    }

    /// <summary>The shoulder's gap to <paramref name="world"/> on the level and in height (tracking space, as
    /// <see cref="PastArm"/>).</summary>
    static void ShoulderGap(bool left, Vector3 world, out float level, out float up)
    {
        HeadFrame(out var head, out _, out var right);
        var shoulder = head + Vector3.down * 0.25f + (left ? -right : right) * 0.18f;
        var to = VRRig.Instance.Origin.InverseTransformPoint(world) - shoulder;
        level = new Vector2(to.x, to.z).magnitude;
        up = to.y;
    }

    /// <summary>A grip closes on the host's right hand (where a helping hand goes). A hand out of a real arm's reach
    /// takes one more step in, then skips the step rather than stretch the scripted arm.</summary>
    /// <param name="left">The gripping hand.</param>
    /// <param name="turnAway">How far (deg, to the right positive) the look stands off the host at the grip; 0 leaves it.</param>
    IEnumerator GripHostHand(bool left, float turnAway = 0f)
    {
        var host = Host();
        // Whichever of the host's hands is nearer this hand's shoulder, as a player reaches for the closer one; a hand
        // held out of reach is taken at the forearm instead, where a player grabs a friend's wrist (MP run 22: the
        // host's outstretched hand stayed 0.04-0.12 m past reach). SocialHands.Find takes hand, elbow and arm alike.
        Vector3 Part()
        {
            Vector3 Nearer(BodypartType a, BodypartType b)
            {
                var pa = HostPart(host, a);
                var pb = HostPart(host, b);
                return PastArm(left, pa) <= PastArm(left, pb) ? pa : pb;
            }
            var hand = Nearer(BodypartType.Hand_L, BodypartType.Hand_R);
            if (PastArm(left, hand) <= 0f)
                return hand;
            var forearm = Nearer(BodypartType.Elbow_L, BodypartType.Elbow_R);
            return PastArm(left, forearm) < PastArm(left, hand) ? forearm : hand;
        }
        // MP run 15: the walk to the host stopped 0.27 m and 0.30 m short of reach.
        yield return StepInToReach(left, Part, () => host.Head);
        // Turned away first when asked: the body and the look turn, the hand still reaches to the side. The angle is the
        // game's, from the body (CharacterGrabbing.cs:253), and a turn pivots on the eye: in b62 a fixed 100 degrees swung
        // the body 0.3 m round it, and with the host 0.5 m away that left 60 to 89, so what is owed is read again.
        yield return TurnAwayFrom(host, turnAway);
        float past = PastArm(left, Part());
        if (past > 0f)
        {
            SetupSkip($"the host's hand is {past:0.00} m past a real arm's reach");
            yield break;
        }
        // On its feet and not sliding: a body sliding down ground too steep to stand carries the hand off the friend's
        // before the grip closes, and the grip then catches the slope (MP run 16, #110: A on a 51 deg slope 0.28 m above
        // the host slid with TooSteep, and the grip started a climb).
        var c = Character.localCharacter;
        bool Footed() =>
            GripIntent.OnFeet(c.data.isGrounded, c.data.sinceGrounded)
            && c.data.sinceFallSlide > 0.5f;
        yield return WaitFor(Footed, 1.5f);
        if (!Footed())
        {
            SetupSkip(
                F(
                    $"A slides on ground too steep to stand, {c.Center.y - host.Center.y:0.00} m above the host"
                )
            );
            yield break;
        }
        yield return MoveTo(left, Part, 0.5f);
        if (turnAway != 0f)
        {
            // The reach moved the body, and the angle with it: 52 to 56 degrees left of 80 in three b66 rounds.
            yield return TurnAwayFrom(host, turnAway);
            yield return MoveTo(left, Part, 0.3f);
        }
        gripMark = CueMark();
        yield return GripTo(left, 1f, 0.1f);
    }

    /// <summary>Turns A until the look stands <paramref name="degrees"/> off the host (to the right positive), in up to four
    /// turns; 0 leaves it.</summary>
    static IEnumerator TurnAwayFrom(Character host, float degrees)
    {
        for (int i = 0; degrees != 0f && i < 4; i++)
        {
            var body = Character.localCharacter;
            float owed = SelfTestChecks.TurnOwed(
                Vector3.SignedAngle(
                    Flat(host.Center - body.Center),
                    Flat(body.data.lookDirection),
                    Vector3.up
                ),
                degrees
            );
            if (owed == 0f)
                break;
            VRRig.Instance.RotateYaw(owed);
            yield return Wait(0.5f);
        }
    }

    /// <summary>When <see cref="GripHostHand"/>'s grip started to close: a cue's window starts here, not before the
    /// step-in (MP run 16, #110: a step-in on a slope spent the 1 s window before the grip closed).</summary>
    float gripMark;

    /// <summary>
    /// feed-refuse: a non-food item (not <c>canUseOnFriend</c>) resting at the host's mouth, trigger up, is refused after
    /// the mouth dwell (CharacterInteractible.HasItemCanUseOnFriend, :90): the CantUse buzz at that hand (no ring, no
    /// tint), and B gets no feed RPC.
    /// </summary>
    IEnumerator FeedRefuse()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        // A small one-hand thing (MP run 7 took the two-hand step's Guidebook, whose two-hand hold kept it from the
        // host's mouth).
        var info = new ItemHoldInfo();
        // As far as food is fetched, five tries (MP run 14: three within 40 m were all out of reach).
        yield return GrabReachable(
            i =>
                !i.canUseOnFriend
                && !IsFood(i)
                // No trigger use of its own: one that has one (MP run 15's Flare) is no hand-over at all, so its
                // trigger stays its own and nothing is refused (HandOver ownUse).
                && !i.CanUsePrimary()
                // Nor an aimed use the trigger reaches another way (MP run 22's piton: SpikeCue's NoWall). The mod
                // says CantUse for any refusal at a friend's mouth now; a plain item keeps the step about that alone.
                && !i.TryGetComponent<ClimbingSpikeComponent>(out _)
                && !i.TryGetComponent<RopeTier>(out _)
                && !i.TryGetComponent<RopeShooter>(out _)
                && !i.TryGetComponent<VineShooter>(out _)
                && !i.TryGetComponent<Constructable>(out _)
                && info.Bind(i)
                && info.Profile.Handedness == Handedness.OneHand,
            null,
            NearItems,
            5,
            nextOnMiss: true,
            spawn: MpPlainItem
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        // Just short of the mouth first, trigger up: refused after the dwell, never nothing (#112).
        bool nearLeft = LocalHold.ItemInLeftHand;
        yield return CarryFoodBack(nearLeft);
        yield return WalkTo(HostCenter, MpSqueezeEye + 0.3f, true);
        if (!stepOk)
            yield break;
        // #112's own case: the host down a slope from A, not on the open level ground the feeds start on.
        yield return HostDownSlope();
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        var rig = VRRig.Instance;
        // The zone SocialHands.UpdateFeed tests: the item's nearest point within FeedRadius of the Head bodypart.
        Vector3 Mouth() => HostPart(host, BodypartType.Head);
        bool left = nearLeft;
        // The host's mouth must be within arm's reach of the head, not on a ledge below (MP run 7: the hand was driven
        // 1.4 m under the floor toward a host down the slope). No step-ins on the slope: they shoved the host and slid A
        // round them onto level ground (guard pass, worn-pack); from the stage's own spot the offer from above reaches.
        // The item carried back first, so neither the warp nor the turn presses it on the host.
        yield return CarryFoodBack(left);
        yield return SlopeHoldStand();
        if (!stepOk || stepSkip != null)
            yield break;
        // Up at the shoulder, clear of both bodies (ClearOfHost): low at the side the item lay against A's own leg and did
        // not turn (rig runs).
        yield return MoveTrack(left, ClearOfHost(left), 0.4f);
        // The item's place on the controller, read once and clear of the host: read every frame it fed the weld's lag back
        // into the aim (MP run 25: the hand jumped 0.9 m as the weld let go and rejoined, and the item left the mouth). It
        // is the controller's own frame, so a turn of the hand carries it.
        yield return HoldingHandSettled();
        var grip = HeldGrip.Of(rig, Script(left), item);
        var gripBefore = grip.World(rig, Script(left));
        // Pointed at the host, the hand held the Compass 0.17 m behind it and 0.22 m over it (rig runs): to put it at a
        // lower mouth the hand had to pass the mouth and go under it, past an arm's length. Turned so the item lies level
        // ahead of the hand, toward the host; the turn then holds through the hold. Over a deep mouth tipped down as far as the
        // hand needs to reach it (MouthTries.TipToReach, #418), its reach in world metres: MpAboveHold is the headset's.
        var toMouth = Mouth() - rig.Head.position;
        float tip = MouthTries.TipToReach(
            -toMouth.y,
            Flat0(toMouth).magnitude,
            grip.Length,
            MpAboveHold * rig.Origin.lossyScale.x - MpAboveReachSpare
        );
        var tipped =
            Flat(toMouth).normalized * Mathf.Cos(tip * Mathf.Deg2Rad)
            + Vector3.down * Mathf.Sin(tip * Mathf.Deg2Rad);
        var turned =
            Quaternion.FromToRotation(
                Quaternion.Inverse(rig.Origin.rotation) * gripBefore,
                rig.Origin.InverseTransformDirection(tipped)
            ) * Script(left).Rotation;
        HoldTurn(left, turned);
        yield return HoldingHandSettled();
        yield return Wait(0.3f);
        var gripSeen = HeldGrip.Of(rig, Script(left), item).World(rig, Script(left));
        Plugin.Log.LogInfo(
            F(
                $"[mptest] feed-refuse turn: tipped {tip:0} deg down for a mouth {-toMouth.y:0.00} m under the eye and {Flat0(toMouth).magnitude:0.00} m out; the item off the hand {gripBefore.x:0.00}, {gripBefore.y:0.00}, {gripBefore.z:0.00} before, {grip.World(rig, Script(left)).x:0.00}, {grip.World(rig, Script(left)).y:0.00}, {grip.World(rig, Script(left)).z:0.00} meant, {gripSeen.x:0.00}, {gripSeen.y:0.00}, {gripSeen.z:0.00} seen; the hand {Quaternion.Angle(Script(left).Rotation, turned):0} deg off the turn; {settleNote}"
            )
        );
        // Where each try ends, all at the first try's height under the mouth: before it by more each time. Straight at
        // the mouth's spot the chest kept a Compass 0.25 m off (rig runs), and lower tries met more of it.
        static float TryAhead(MouthTries t) => MpAboveAheads[t.Try];
        // Where each approach starts and draws back to: down before their face at its height (MouthTries.FromAbove).
        Vector3 OutTrack(MouthTries t)
        {
            var m = Mouth();
            var outAt = MouthTries
                .FromAbove(
                    m.N(),
                    rig.Head.position.N(),
                    (m + Vector3.up).N(),
                    MouthTries.FirstHeight,
                    TryAhead(t)
                )
                .U();
            return VRInput.HeadPosition
                + Vector3.ClampMagnitude(
                    rig.Origin.InverseTransformPoint(outAt - grip.World(rig, Script(left)))
                        - VRInput.HeadPosition,
                    MpAboveHold
                );
        }
        // A visit of its own: at the side for the turn, and carried back low, the item still lay in the band, which refused
        // it there before the rest and stood silent through it (rig runs: near 1, standing 7.5-9.3 s).
        yield return MoveTrack(left, ClearOfHost(left), 0.4f);
        yield return WaitFor(() => Social.SocialHands.Instance.FeedState == HandOverState.None, 2f);
        // The near band's refusal comes only with the view on them (HandOver.Watches).
        LookAtPoint(Mouth());
        Affordance.ResetGate();
        float nearMark = CueMark();
        yield return MpRestInBandFromAbove(
            left,
            item,
            host,
            grip,
            () => CueLog.Capture.Buzzed(left, DenyReason.CantUse, nearMark, out _)
        );
        yield return ExpectBuzz(left, DenyReason.CantUse, nearMark, 0.5f);
        if (!stepOk)
        {
            var keeper = AvatarPoseDriver.Of(Character.localCharacter);
            failNote += F(
                $"; the item rested {bandGap:0.00} m from the host's mouth with the trigger up, its place {bandPlace:0.00} m (band {MpBandLow:0.00}-{MpBandHigh:0.00}){(keeper != null && keeper.HeldBackBody == host ? ", the host's body holding it off: silence (case held off)" : "")}"
            );
            yield break;
        }
        var nearCue = cueNote;
        EndGlance();
        Affordance.ResetGate();
        // Out of the band's visit, to the side, then to where the first try starts.
        yield return MoveTrack(left, ClearOfHost(left), 0.4f);
        yield return WaitFor(() => Social.SocialHands.Instance.FeedState == HandOverState.None, 2f);
        // Back on the slope's spots: the rest in the band can shove the host down it (worn-pack: 1.04 m apart after it,
        // the eye 0.89 m from the mouth, past the reach).
        yield return SlopeHoldStand();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return MoveTrack(left, OutTrack(new MouthTries()), 0.5f);
        var c = Character.localCharacter;
        float gap = Vector3.Distance(rig.Head.position, Mouth());
        // The feed reach, as feed: the hand held out MpFeedHold and the zone around the item. Farther, the clamped
        // hand cannot bring the item to the mouth (MP run 17, #112: a host 0.2 m down the slope, A's eye 0.97 m from
        // their mouth after the step-in, the item never counted a frame at the mouth).
        if (gap > MpFeedReach)
        {
            Fail(
                F(
                    $"not in reach of the host's mouth after stepping in: A's eye {gap:0.00} m from it ({FlatDistance(c.Center, host.Center):0.00} m level, the mouth {Mouth().y - rig.Head.position.y:+0.00;-0.00} m from the eye's height), reach {MpFeedReach:0.00} m; {mouthStepNote}; {slopeNote}"
                )
            );
            yield break;
        }
        // Still down the slope at the hold, after the step-ins came down it (#112): else the case was not played.
        float holdDrop = DownhillDrop(c, host);
        string slope = F(
            $"the host's ground {holdDrop:0.00} m under A's, their mouth {rig.Head.position.y - Mouth().y:0.00} m under A's eye at the hold (middles {c.Center.y - host.Center.y:0.00} m, game ground {c.data.groundPos.y - host.data.groundPos.y:0.00} m apart in height, {FlatDistance(c.Center, host.Center):0.00} m level, A {Vector3.Angle(Flat(c.Center - host.Center), -slopeDown):0} deg off the uphill line, the host {FlatDistance(host.Center, slopeLower):0.00} m off their spot); {slopeNote}"
        );
        if (!SelfTestChecks.DownhillAtHold(holdDrop))
        {
            SetupSkip("the host is no longer down the slope at the hold: " + slope);
            yield break;
        }
        Face(Mouth());
        // The look on the host's face, as a player feeding a friend looks at them: following a hand that hung low took
        // the look 60 deg down (MP run 17).
        LookAtPoint(Mouth());
        // A hand-over (HandOver): resting at the mouth with the trigger up is the try, as with food (issue #14), so
        // after the mouth dwell it is refused with no squeeze. Only the dwell's own refusal proves that (#112): a near
        // band's on a new visit (the walk back can end the last) or a ring still standing does not. The product's zone
        // also counts a friend's body keeping the item with its place at the mouth (HandOver.HeldOffAtSpot), so the
        // step reads which rule refused (SocialHands.FeedRefusals), not its own measure of the zone.
        var social = Social.SocialHands.Instance;
        // Refused on the way in, the item stands refused and silent for the rest of that visit (b66: the buzz came 0.3 s
        // before the hold): out of the band first, so the hold is a visit of its own.
        if (social.FeedState == HandOverState.Refused)
        {
            yield return MoveTrack(left, ClearOfHost(left), 0.4f);
            yield return WaitFor(() => social.FeedState == HandOverState.None, 2f);
        }
        Affordance.ResetGate();
        float prevMark = CueMark();
        int dwellBefore = social.FeedRefusals(HandOverRefusal.Dwell);
        int nearBefore = social.FeedRefusals(HandOverRefusal.Near);
        int dwellStart = dwellBefore;
        int nearSeen = nearBefore;
        float nearAt = float.NegativeInfinity;
        // The buzz counts from the frame before the dwell's refusal was seen, and past a near band's buzz triple
        // (0.17 s) just before it, so the near band's pulses cannot stand in for it.
        float dwellMark = -1f;
        float dwellGap = 0f;
        float dwellPlace = 0f;
        bool dwellKept = false;
        // #112's two cases, each passing only with its own cue: the item itself at the mouth (the dwell), or held off by
        // the host's head and shoulders (the dwell through the keep, or the near band). The first ends the hold; the
        // second is kept while a try is left to reach the first.
        bool mouthCue = false;
        float restMark = -1f;
        float restGap = 0f;
        float restPlace = 0f;
        bool restKept = false;
        string heldOffRule = null;
        float heldOffMark = -1f;
        float heldOffGap = 0f;
        float heldOffPlace = 0f;
        float nearHeldMark = -1f;
        float nearHeldGap = 0f;
        float nearHeldPlace = 0f;
        // Held off with nothing said and nothing standing: the silence #112 is about.
        float silentKept = 0f;
        float silentMost = 0f;
        float ownSlot = 0f;
        float dwellSeen = 0f;
        // A try met silence: a fail, whatever an earlier try was told (#112, "112 A").
        string silence = null;
        var tries = new MouthTries();
        bool wasBack = false;
        float end = Now + 15f;
        float best = float.MaxValue;
        float atMouth = 0f;
        float standsFor = 0f;
        float mouthPlace = float.MaxValue;
        var standAt = c.Center;
        float shortMax = 0f;
        float traceAt = 0f;
        var driver = AvatarPoseDriver.Of(c);
        while (Now < end && item != null && HeldItem() == item)
        {
            var mouth = Mouth();
            // The item's nearest point from the mouth, for the note (SocialHands.UpdateFeed's measure).
            float gapNow = Social.SocialHands.FeedGap(item, mouth);
            float placeNow = Social.SocialHands.FeedPlaceGap(item, mouth);
            bool keptNow = driver != null && driver.HeldBackBody == host;
            best = Mathf.Min(best, gapNow);
            bool inZone = gapNow <= Social.SocialHands.FeedRadius;
            tries.Update(gapNow, placeNow, Time.unscaledDeltaTime);
            if (tries.Back != wasBack)
            {
                wasBack = tries.Back;
                // In again: the visit the item drew back from can still stand, refused and silent, with its refusal counted
                // on the way out (b66: 3.0 s at the mouth, no second buzz). Out until it is over.
                if (!wasBack && dwellMark < 0f && social.FeedState == HandOverState.Refused)
                {
                    yield return MoveTrack(left, ClearOfHost(left), 0.4f);
                    yield return WaitFor(() => social.FeedState == HandOverState.None, 2f);
                    end = Now + 15f;
                }
                // Drawn back or in again: the next refusal is a new visit's, and its buzz must not fall to the limit.
                dwellMark = -1f;
                dwellBefore = social.FeedRefusals(HandOverRefusal.Dwell);
                Affordance.ResetGate();
            }
            if (social.FeedRefusals(HandOverRefusal.Near) != nearSeen)
            {
                nearSeen = social.FeedRefusals(HandOverRefusal.Near);
                if (
                    nearHeldMark < 0f
                    && SelfTestChecks.RefuseCase(HandOverRefusal.Near, gapNow, keptNow)
                        == FeedRefuseCase.HeldOff
                )
                {
                    nearHeldMark = prevMark;
                    nearHeldGap = gapNow;
                    nearHeldPlace = placeNow;
                }
                nearAt = CueMark();
                // The near band's cue a moment ago must not swallow the mouth's in the rate limit (DenyGate).
                Affordance.ResetGate();
            }
            if (
                heldOffRule == null
                && nearHeldMark >= 0f
                && CueLog.Capture.Buzzed(left, DenyReason.CantUse, nearHeldMark, out _)
            )
            {
                heldOffRule = "near band";
                heldOffMark = nearHeldMark;
                heldOffGap = nearHeldGap;
                heldOffPlace = nearHeldPlace;
            }
            if (dwellMark < 0f && social.FeedRefusals(HandOverRefusal.Dwell) > dwellBefore)
            {
                dwellMark = Mathf.Max(prevMark, nearAt + 0.2f);
                dwellSeen = Now;
                dwellGap = gapNow;
                dwellPlace = placeNow;
                dwellKept = keptNow;
            }
            atMouth = inZone ? atMouth + Time.unscaledDeltaTime : atMouth;
            if (inZone)
                mouthPlace = Mathf.Min(mouthPlace, placeNow);
            standsFor =
                social.FeedState == HandOverState.Refused
                    ? standsFor + Time.unscaledDeltaTime
                    : standsFor;
            bool onSlot = Inventory.BodyInventory.Instance.TakesHeld(c, left);
            ownSlot = onSlot ? ownSlot + Time.unscaledDeltaTime : ownSlot;
            // Own slot or not: a slot yields only to an item the friend can take, never to a refusal
            // (HandOver.YieldsToOwnSlot). Keep-silent mutant: held off 7 s with the hand on A's own slot, nothing counted.
            silentKept =
                keptNow
                && !tries.Back
                && social.FeedState == HandOverState.None
                && placeNow <= Social.SocialHands.NearFriendRadius
                    ? silentKept + Time.unscaledDeltaTime
                : social.FeedState == HandOverState.None ? silentKept
                : 0f;
            silentMost = Mathf.Max(silentMost, silentKept);
            if (driver != null && driver.ReachGap(left, out float shortNow))
                shortMax = Mathf.Max(shortMax, shortNow);
            // To a friend lower down the item goes down before their face first, then in under the head's ball
            // (MouthTries.FromAbove): straight from above the ball held it 0.26-0.42 m off (#112, dummy runs).
            var placeWorld =
                rig.Origin.TransformPoint(Script(left).Position) + grip.World(rig, Script(left));
            var aim = MouthTries
                .FromAbove(
                    mouth.N(),
                    rig.Head.position.N(),
                    placeWorld.N(),
                    MouthTries.FirstHeight,
                    TryAhead(tries)
                )
                .U();
            OfferStep(
                left,
                grip,
                mouth,
                placeNow,
                tries,
                back: OutTrack(tries),
                hold: MpAboveHold,
                itemOut: !inZone,
                at: aim
            );
            if (Now >= traceAt)
            {
                traceAt = Now + 0.25f;
                var toEye = Flat(rig.Head.position - mouth);
                Plugin.Log.LogInfo(
                    F(
                        $"[mptest] feed-refuse hold: try {tries.Try}{(tries.Back ? " back" : "")}, item {gapNow:0.00} m, place {placeNow:0.00} m off the mouth (ahead {Vector3.Dot(placeWorld - mouth, toEye):0.00}, up {placeWorld.y - mouth.y:+0.00;-0.00}; the item ahead {Vector3.Dot(item.Center() - mouth, toEye):0.00}, up {item.Center().y - mouth.y:+0.00;-0.00}), aim ahead {Vector3.Dot(aim - mouth, toEye):0.00} up {aim.y - mouth.y:+0.00;-0.00}, hand {Vector3.Distance(Script(left).Position, VRInput.HeadPosition):0.00} m from the eye (ahead {Vector3.Dot(rig.Origin.TransformPoint(Script(left).Position) - rig.Head.position, -toEye):0.00}, up {rig.Origin.TransformPoint(Script(left).Position).y - rig.Head.position.y:+0.00;-0.00}), item off the hand ahead {Vector3.Dot(grip.World(rig, Script(left)), -toEye):0.00} up {grip.World(rig, Script(left)).y:+0.00;-0.00}, kept {keptNow}, state {social.FeedState}"
                    )
                );
            }
            if (
                dwellMark >= 0f
                && CueLog.Capture.Buzzed(left, DenyReason.CantUse, dwellMark, out _)
            )
            {
                if (
                    SelfTestChecks.RefuseCase(HandOverRefusal.Dwell, dwellGap, dwellKept)
                    == FeedRefuseCase.AtMouth
                )
                {
                    mouthCue = true;
                    restMark = dwellMark;
                    restGap = dwellGap;
                    restPlace = dwellPlace;
                    restKept = dwellKept;
                    break;
                }
                if (heldOffRule == null)
                {
                    heldOffRule = "mouth dwell";
                    heldOffMark = dwellMark;
                    heldOffGap = dwellGap;
                    heldOffPlace = dwellPlace;
                }
                // Held off: brought in again another way while a try is left, for the item itself at the mouth.
                if (tries.Last)
                    break;
                tries.GiveUp();
                dwellMark = -1f;
            }
            // Any refusal ends its approach above, so an item at rest in the zone this long met none: a buzz from an
            // earlier approach, with the body keeping the item off, must not stand for it (#112).
            else if (!tries.Back && tries.Rested >= MpSilentRest)
            {
                silence =
                    "silence (case at the mouth): the item rested in the zone with no refusal from the mouth dwell: ";
                break;
            }
            // The dwell refused and no buzz came with it.
            else if (dwellMark >= 0f && Now - dwellSeen > 0.5f)
            {
                silence = "the mouth dwell refused the item but no CantUse buzz came: ";
                break;
            }
            // Held off this long with nothing said: the player is left with nothing (#112).
            if (silentKept >= MpSilentRest)
            {
                silence = F(
                    $"silence (case held off): the host's body held the item off {silentKept:0.0} s with no refusal from the near band or the mouth dwell: "
                );
                break;
            }
            prevMark = CueMark();
            yield return null;
        }
        string itemName = item != null ? item.name : "the item";
        string held = F(
            $"{itemName} came within {GapNote(best)} of the host's mouth (nearest point, zone {Social.SocialHands.FeedRadius:0.00}), {atMouth:0.0} s at the mouth, its place {GapNote(mouthPlace)} off there, the refusal standing {standsFor:0.0} s, held off with nothing said up to {silentMost:0.0} s; A's eye {gap:0.00} m from it at the start, the body moved {FlatDistance(c.Center, standAt):0.00} m during the hold, {tries.Try + 1} approach(es) from above with the item tipped {tip:0} deg down, the last to {TryAhead(tries):0.00} m before the mouth and {-MouthTries.FirstHeight:0.00} m under it, the hand on A's own slot {ownSlot:0.0} s, the drawn hand up to {shortMax:0.00} m short of its controller, the item {grip.Length:0.00} m from the controller; downhill: {slope}"
        );
        string counts = F(
            $"refusals in the hold: near {social.FeedRefusals(HandOverRefusal.Near) - nearBefore}, dwell {social.FeedRefusals(HandOverRefusal.Dwell) - dwellStart}; last hand-over state {social.FeedState}"
        );
        // Either case passes with its own cue (decision 2026-12-17, "112 A"); silence fails by name, whichever case.
        if (silence != null || (!mouthCue && heldOffRule == null))
        {
            Fail(
                (
                    silence
                    ?? "no refusal from the near band or the mouth dwell while the item was offered: "
                )
                    + held
                    + (
                        heldOffRule != null
                            ? F($"; an earlier try was held off and the {heldOffRule} said so")
                            : ""
                    )
                    + "; "
                    + counts
            );
            yield break;
        }
        if (!mouthCue)
        {
            restMark = heldOffMark;
            restGap = heldOffGap;
            restPlace = heldOffPlace;
        }
        yield return ExpectBuzz(left, DenyReason.CantUse, restMark, 0.5f);
        if (!stepOk)
            yield break;
        var restCue = mouthCue
            ? F(
                $"case at the mouth: mouth dwell CantUse in the zone (item {restGap:0.00} m from the mouth, its place {GapNote(restPlace)}, the host keeping it a frame later {restKept}): {cueNote}"
            )
            : F(
                $"case held off: {heldOffRule} CantUse while the host's body held the item {restGap:0.00} m from the mouth, its place {GapNote(restPlace)}: {cueNote}"
            );
        // The squeeze is the other try: buzzed on each press, wherever the body kept the item (HandOver.Step at
        // the mouth, the item's own refusal beside it).
        Affordance.ResetGate();
        float squeeze = CueMark();
        Script(left).Trigger = 1f;
        yield return ExpectBuzz(left, DenyReason.CantUse, squeeze, 0.5f);
        Script(left).Trigger = 0f;
        if (stepOk)
            stepNote =
                $"just short of the mouth: {nearCue}; {held}; at rest: {restCue}; squeezed: {cueNote}";
        else
            Note(held);
    }

    /// <summary>reach-deny: an empty hand grips a host who needs no help (CharacterGrabbing.TargetCanBeHelped,
    /// :293): the NotInTrouble buzz at that hand (no ring), and no reach starts.</summary>
    IEnumerator ReachDeny()
    {
        yield return ToHost(0.6f);
        if (!stepOk || stepSkip != null)
            yield break;
        var c = Character.localCharacter;
        if (CharacterGrabbing.TargetCanBeHelped(Host(), c))
        {
            stepSkip = "the host needs help now (reach covers it)";
            yield break;
        }
        LookAtHand(false);
        yield return GripHostHand(false);
        if (stepSkip != null)
            yield break;
        yield return ExpectBuzz(false, DenyReason.NotInTrouble, gripMark);
        if (!stepOk)
            yield break;
        for (float end = Now + 0.5f; Now < end; )
        {
            if (c.data.isReaching)
            {
                Fail("a reach started on a host who needs no help");
                yield break;
            }
            yield return null;
        }
        stepNote = "grip on a fine host refused; " + cueNote;
    }

    /// <summary>reach: the host is asked to get webbed (<see cref="MpRequest.Web"/>), so the game lets a friend help
    /// (CharacterGrabbing.TargetCanBeHelped, :293); a grip on their hand holds the game's reach and it catches them
    /// (GUIManager.Grasp after CharacterGrabbing.Reach, :247-276).</summary>
    /// <summary>
    /// reach-look: the host is webbed (<see cref="MpRequest.Web"/>), A grips their hand while looking well to the side,
    /// past the game's 60 degree reach cone (CharacterGrabbing.cs:252-253): nobody is pulled up, so A must get
    /// WrongAngle at the hand once (SocialHands.UpdateReachLook), not a silent grip, even while someone else pulls A
    /// (GUIManager.Grasp every frame of the window, #403 F48). Then A looks at them and the game's reach catches them
    /// (GUIManager.Grasp after CharacterGrabbing.Reach).
    /// </summary>
    IEnumerator MpReachLook()
    {
        var c = Character.localCharacter;
        yield return ReachOutWebbed();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return ToHost(0.6f);
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        ReachPalmUp();
        // Off the host first, then GripHostHand's step in to an arm's length: with them nearer the eye than the body is
        // (0.25 m; b62's r4 stood 0.45 m from body to body), no turn takes the look out of the cone, as the body swings round to
        // their other side.
        yield return MpStandOff(host);
        // Turned until the look is 80 degrees left of the host, the right hand reaching out to the side: the body and
        // the look turn together (MP run 24: a head glance alone left the look 21 degrees off, inside the cone).
        yield return GripHostHand(false, -80f);
        FreeTurn(false);
        if (stepSkip != null)
            yield break;
        float off = Vector3.Angle(c.data.lookDirection, host.Center - c.Center);
        // A clear margin past the game's cone, so the reach plainly cannot catch.
        if (off <= SocialIntent.ReachConeDegrees + 5f)
        {
            SetupSkip(
                F(
                    $"the turn left the look {off:0} deg off the host, too close to the game's {SocialIntent.ReachConeDegrees:0} deg cone for a clear test (wanted over {SocialIntent.ReachConeDegrees + 5f:0})"
                )
            );
            yield break;
        }
        // Held outside the cone through the cue window, as a player keeps looking away: whenever the look drifts back
        // toward the host, the body turns away again, the hand kept where it holds them (MP run 17, #113: past 65 deg at
        // the grip, 57 deg by the end of the window, and no cue).
        float atGrip = off;
        float minOff = off;
        int turnsBack = 0;
        float nextTurn = 0f;
        var rig = VRRig.Instance;
        int grasps = 0;
        for (
            float end = gripMark + 2f;
            Now < end && !CueLog.Capture.Fired(false, DenyReason.WrongAngle, gripMark, out _);

        )
        {
            // Someone else's pull on A meanwhile (#403 F48): the game's GUIManager.Grasp, as another player's reach
            // or a helping hand calls it on the one pulled (CharacterGrabbing.cs:276, :286). A's own reach caught
            // nobody, so the cue is still owed. Every frame: a call before the grip counts as a reach does nothing.
            GUIManager.instance.Grasp();
            grasps++;
            float now = Vector3.Angle(c.data.lookDirection, host.Center - c.Center);
            minOff = Mathf.Min(minOff, now);
            // The character's look follows the rig a frame or more late: one turn per 0.15 s, not one per stale frame.
            if (now < atGrip - 2f && Now >= nextTurn)
            {
                var hand = rig.Origin.TransformPoint(Script(false).Position);
                float side = Vector3.SignedAngle(
                    Flat(host.Center - c.Center),
                    Flat(c.data.lookDirection),
                    Vector3.up
                );
                rig.RotateYaw((side >= 0f ? 1f : -1f) * (atGrip - now));
                SetHand(false, rig.Origin.InverseTransformPoint(hand));
                nextTurn = Now + 0.15f;
                turnsBack++;
            }
            yield return null;
        }
        string lookNote = F(
            $"look {atGrip:0} deg off the host at the grip, at least {minOff:0} deg through the window, {Vector3.Angle(c.data.lookDirection, host.Center - c.Center):0} deg at its end, turned away again {turnsBack} time(s) (cone {SocialIntent.ReachConeDegrees:0}), A grasped by someone else {grasps} frame(s)"
        );
        if (minOff <= SocialIntent.ReachConeDegrees)
        {
            Fail("the look drifted into the reach cone before the cue: " + lookNote);
            yield break;
        }
        // Every client runs the reach against its own copy of A (CharacterGrabbing.cs:253), and a stance push at the grip
        // carried B's copy of A into B's cone while A read 72 deg: B was free 0.28 s after the grip, before the cue's 0.4 s
        // dwell, and a freed friend owes no cue (Validate). Nothing was tested. A B still webbed with no cue stays a failure.
        if (
            !CueLog.Capture.Fired(false, DenyReason.WrongAngle, gripMark, out _)
            && !CharacterGrabbing.TargetCanBeHelped(host, c)
            && c.data.sinceGrabFriend >= 0.3f
        )
        {
            SetupSkip("B's own client caught the reach before the cue's dwell: " + lookNote);
            yield break;
        }
        yield return ExpectCue(false, DenyReason.WrongAngle, gripMark, false, 2f);
        if (!stepOk)
        {
            // MP run 20 missed the cue with nothing to tell a look inside the cone from a reach the game caught.
            stepNote = F(
                $"{lookNote}, caught {c.data.sinceGrabFriend < 0.3f}, grip {PeakXR.Interact.PhysicalInteraction.HandAction(false)}"
            );
            yield break;
        }
        if (c.data.sinceGrabFriend < 0.3f)
        {
            Fail("the reach caught the host while A looked away: the cue is wrong");
            yield break;
        }
        var cue = cueNote;
        Face(host.Center);
        LookAtPoint(host.Center);
        yield return Until(
            () => c.data.sinceGrabFriend < 0.3f,
            3f,
            F(
                $"looking at the host, the reach still never caught them (look {Vector3.Angle(c.data.lookDirection, host.Center - c.Center):0} deg off)"
            )
        );
        EndGlance();
        if (stepOk)
            stepNote =
                "looking away ("
                + lookNote
                + "): "
                + cue
                + "; looking at them: caught"
                + $"; reach-out {SocialHands.Instance.ReachOutFriend(false) != null}";
    }

    /// <summary>The right palm straight up before the hand goes out to the host's: about 90 degrees off a friend on the
    /// level whichever way the rig then turns, so the open hand does not reach (#451) before the grip under test.</summary>
    void ReachPalmUp()
    {
        HeadFrame(out _, out var forward, out _);
        HoldTurn(false, PalmTurn(false, forward, Vector3.up));
    }

    IEnumerator MpReach()
    {
        var c = Character.localCharacter;
        yield return ReachOutWebbed();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return ToHost(0.6f);
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        ReachPalmUp();
        yield return GripHostHand(false);
        FreeTurn(false);
        if (stepSkip != null)
            yield break;
        // The game's reach only catches a friend within 60 degrees of the look (CharacterGrabbing.Reach, :253),
        // every client from the synced look: a player pulling a friend up looks at them (MP run 18: the head still
        // glanced 57 degrees down at the hand from reach-deny, and the reach never caught).
        LookAtPoint(host.Center);
        yield return Until(
            () => c.data.sinceGrabFriend < 0.3f,
            3f,
            F(
                $"the reach never caught the host (look {Vector3.Angle(c.data.lookDirection, host.Center - c.Center):0} deg off them, host webbed {host.refs.afflictions.isStruggling})"
            )
        );
        if (!stepOk)
        {
            EndGlance();
            yield break;
        }
        yield return PeerShot("mid-reach");
        // A's own catch is local: the web comes off on the host's own client, when its copy of A's reach passes the
        // same test from the synced look and reaching flag (CharacterGrabbing.Reach, :250-260, SubtractStatus Web on
        // every client, the owner's counting), which B saw 0.24 s after A's checkpoint in MP run 24. Keep the reach
        // held until A sees the host free (statuses synced back, SyncStatusesRPC), so the checkpoint is not early.
        float caughtAt = Now;
        yield return WaitFor(() => !host.refs.afflictions.isStruggling, 3f);
        EndGlance();
        if (host.refs.afflictions.isStruggling)
            Fail(
                F(
                    $"A's reach caught the host, but the host was still webbed 3 s later (look {Vector3.Angle(c.data.lookDirection, host.Center - c.Center):0} deg off them)"
                )
            );
        else
            stepNote = F(
                $"reached and caught the host; free of the web {Now - caughtAt:0.0} s later; reach-out {SocialHands.Instance.ReachOutFriend(false) != null}"
            );
    }

    /// <summary>
    /// kick-mode (the host's custom run sets HelpingHand to kick, CharacterGrabbing.cs:33): a grip on the host's hand
    /// must not kick (no stamina spent, no RPCA_Fall on B), nor an open palm held at them (<see cref="KickOpenPalm"/>). Then #406's look down: the game kicks along the look, levelled
    /// only when it points up (KickRoutine, CharacterGrabbing.cs:209-218). Looking well down at the standing host, the
    /// shove must be refused WrongAngle at the hand, with no kick, no stamina spent and no fall (<see cref="KickLookDown"/>).
    /// Then both open palms pushed at the host on the level kick through the game's own reach press
    /// (CharacterGrabbing.cs:104). Last, the host lies passed out more than the cone below A, and A looks down at them:
    /// that shove must kick, and the host must fall (<see cref="KickLowFriend"/>).
    /// </summary>
    IEnumerator KickMode()
    {
        if (RunSettings.GetValue(RunSettings.SETTINGTYPE.HelpingHand) != 1)
        {
            stepSkip = "the host's run has no kick mode";
            yield break;
        }
        yield return ToHost(0.7f);
        if (!stepOk || stepSkip != null)
            yield break;
        var c = Character.localCharacter;
        float stamina = c.data.currentStamina;
        yield return GripHostHand(false);
        if (stepSkip != null)
            yield break;
        for (float end = Now + 1f; Now < end; )
        {
            if (c.data.isKicking)
            {
                Fail("a grip on the host kicked them");
                yield break;
            }
            yield return null;
        }
        yield return HandsRelease();
        var host = Host();
        if (host == null)
        {
            SetupSkip("no host");
            yield break;
        }
        yield return KickOpenPalm(c, host);
        if (!stepOk || stepSkip != null)
            yield break;
        // Both look cases script the head; a timeout or failure gives it back.
        bodyRestore += ReleaseHead;
        yield return KickLookDown(c, host);
        if (!stepOk || stepSkip != null)
            yield break;
        string downNote = kickNote;
        yield return ShoveReady();
        yield return ShovePush(0f);
        yield return Until(() => c.data.isKicking, 1f, "the shove did not kick");
        if (!stepOk)
            yield break;
        yield return KickLowFriend(c, host);
        if (stepOk && stepSkip == null)
            stepNote = F(
                $"grip and open palm kept stamina {stamina:0.00}; {downNote}; level shove kicked; {kickNote}"
            );
    }

    /// <summary>
    /// kick-mode's open palm (#451): the host webbed, since a palm at a friend who needs nothing proves nothing, and an open
    /// palm held on them for 1 s. In kick mode the same button kicks, so it must neither kick, spend stamina nor reach. The
    /// web comes off again for the look and shove cases. Mutant: the <c>KickMode</c> gate dropped from
    /// <c>UpdateReachOut</c>.
    /// </summary>
    IEnumerator KickOpenPalm(Character c, Character host)
    {
        yield return ReachOutWebbed();
        if (!stepOk || stepSkip != null)
            yield break;
        float stamina = c.data.currentStamina;
        try
        {
            yield return ReachOutNoReach(
                false,
                host,
                "open palm in kick mode",
                () => ReachOutPose(false, host.Center),
                1f,
                also: () =>
                    c.data.isKicking ? "it kicked"
                    : c.data.currentStamina < stamina - 0.05f
                        ? F($"it spent stamina: {stamina:0.00} to {c.data.currentStamina:0.00}")
                    : null
            );
            if (!stepOk)
                yield break;
            yield return ReachOutPark();
            yield return HostWake();
        }
        finally
        {
            FreeTurn(true);
            FreeTurn(false);
        }
    }

    /// <summary>What the last #406 look case saw, for the step's note.</summary>
    string kickNote;

    /// <summary>How far (deg) the head pitches down at the standing host: past the game's cone with room to spare, while
    /// the level look stays on them. The script's default cone is 45 deg (CharacterGrabbing.cs:25), the game's character
    /// reads 55: at 60 the pitched look sat on the cone's edge plus the margin, 60 deg off, and the setup failed (dummy run).</summary>
    const float KickLookDownPitch = 70f;

    /// <summary>The margin (deg) each look case keeps from the game's kick cone on both looks, so the case tells the
    /// pitched look from the level one.</summary>
    const float KickConeMargin = 5f;

    /// <summary>The step (m) the friend lies at the foot of for the look down at a friend lying below: deep enough that
    /// their centre is past the cone under A's level look, shallow enough to stay within the kick's 2.5 m.</summary>
    // 1, not 1.25: at 0.97 no lip within 60 m was 1.25-1.5 m deep with a level floor at its foot (dummy run).
    const float KickStepMin = 1f;

    const float KickStepMax = 1.5f;

    /// <summary>How much nearer the face (m) than the lip's hang point the friend lies at its foot.</summary>
    const float KickStepIn = 0.12f;

    /// <summary>The band (deg under the level, A's centre to the friend's) the look-down stands in: past the 55 deg
    /// cone and its margin, and inside the shove's 50-70 deg of the palms pushed down (<see cref="KickLowPush"/>) with
    /// the head's 80 deg pitch.</summary>
    const float KickDownLow = 63f;

    const float KickDownHigh = 76f;

    const float KickDownMid = 69f;

    /// <summary>A moved on the lip so its centre stands over <paramref name="centre"/>, by a warp (<see cref="MpWarp"/>)
    /// as LedgeSpot put it there: a walk turned A about its eyes, 0.25 m ahead of its centre, so a 0.4 m step back moved
    /// the centre 0.9 m (dummy run at 1.10), and a short step forward overshot to 0.5 m.</summary>
    IEnumerator KickStandAt(Character c, Vector3 centre) =>
        MpWarp(
            c,
            CentreOver(c, new Vector3(centre.x, ledgeStand.y + 0.1f, centre.z)),
            "the look-down's stand on the lip"
        );

    /// <summary>How far out (m, level) a friend <paramref name="under"/> m below lies at <see cref="KickDownMid"/>.</summary>
    static float KickLevelFor(float under) => under / Mathf.Tan(KickDownMid * Mathf.Deg2Rad);

    /// <summary>How far (m) under the lip's top the ground must lie to count as past its edge.</summary>
    const float KickEdgeDrop = 0.6f;

    /// <summary>How far (m, level) the friend laid at the look-down step's foot may settle from it before it is laid
    /// again.</summary>
    const float KickFootRoll = 0.5f;

    /// <summary>How far (m) the look-down looks for its lip when none is within <see cref="LedgeRadius"/>.</summary>
    const float KickFarRadius = 120f;

    /// <summary>How far (m) the level floor at the look-down step's foot reaches out from it.</summary>
    const float KickFloorOut = 1f;

    /// <summary>How near (m, level) A's centre comes to the lip's top edge when it steps toward the friend lying below:
    /// its body's half width and a margin, so A stays on top.</summary>
    const float KickEdgeKeep = 0.35f;

    /// <summary>How far (m, level) along <paramref name="dir"/> from <paramref name="from"/> the ground stays within
    /// <see cref="KickEdgeDrop"/> of <paramref name="top"/>, probed every 5 cm up to 2 m: the lip's top edge. A lip's top
    /// can dip or rise a few tenths of a metre; a 0.3 m bound read a dip 0.5 m ahead as the edge, and 0.13 m later the
    /// same probe found the edge 0.65 m on (dummy run at 0.97).</summary>
    static float EdgeAhead(Vector3 from, Vector3 dir, float top)
    {
        for (float s = 0f; s < 2f; s += 0.05f)
        {
            var at = new Vector3(from.x, top, from.z) + dir * s;
            if (
                !Physics.Raycast(
                    at + Vector3.up,
                    Vector3.down,
                    out var hit,
                    1f + KickEdgeDrop,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
                || hit.point.y < top - KickEdgeDrop
            )
                return s;
        }
        return 2f;
    }

    /// <summary>How far (deg) under the level the palms push at a friend lying below: inside ShoveGesture's 60 deg of the
    /// level forward and within ShoveTarget's 60 deg of a friend 50-70 deg down.</summary>
    const float KickLowPush = 40f;

    /// <summary>The game's kick direction (CharacterGrabbing.cs:212-217): the look, levelled only when it points up.</summary>
    static Vector3 GameKickLook(Vector3 look)
    {
        if (look.y > 0f)
        {
            look.y = 0f;
            look.Normalize();
        }
        return look;
    }

    /// <summary>The kick geometry A has now against <paramref name="host"/>: the angle off the game's kick look and off
    /// the level look, and the distance, centre to centre as KickRoutine measures (CharacterGrabbing.cs:211-219).</summary>
    static void KickGeometry(
        Character c,
        Character host,
        out float pitched,
        out float level,
        out float distance
    )
    {
        var to = host.Center - c.Center;
        pitched = Vector3.Angle(GameKickLook(c.data.lookDirection), to);
        level = Vector3.Angle(Flat(c.data.lookDirection), to);
        distance = to.magnitude;
    }

    static string KickGeometryNote(Character c, Character host)
    {
        KickGeometry(c, host, out float pitched, out float level, out float distance);
        return F(
            $"look {pitched:0} deg off the host, the level look {level:0} deg, {distance:0.00} m centre to centre (cone {c.refs.grabbing.kickAngle:0}, reach {c.refs.grabbing.kickDistance:0.00}), the host {(host.Center - c.Center).y:0.00} m below"
        );
    }

    /// <summary>Both hands to the rest pose under the head as it is now, slowly: a pitched head moved it, and only the push
    /// may be fast (ShoveGesture re-arms once both hands slow).</summary>
    IEnumerator ShoveReady()
    {
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(true, Rest(head, forward, -right).Position, 0.2f);
        yield return MoveTrack(false, Rest(head, forward, right).Position, 0.2f);
        yield return null;
    }

    /// <summary>Both open palms pushed 0.45 m in 0.15 s (3 m/s, ShoveGesture), <paramref name="down"/> degrees under the
    /// level forward.</summary>
    IEnumerator ShovePush(float down)
    {
        HeadFrame(out _, out var forward, out _);
        var l = Script(true).Position;
        var r = Script(false).Position;
        float rad = down * Mathf.Deg2Rad;
        var push = (forward * Mathf.Cos(rad) + Vector3.down * Mathf.Sin(rad)) * 0.45f;
        float start = Now;
        while (Now - start < 0.15f)
        {
            float t = (Now - start) / 0.15f;
            SetHand(true, l + push * t);
            SetHand(false, r + push * t);
            yield return null;
        }
    }

    /// <summary>
    /// #406, a look down at a friend standing level: the head pitched <see cref="KickLookDownPitch"/> down while the
    /// level look stays on the host. The game's kick would miss them (KickRoutine, CharacterGrabbing.cs:212-219), so the
    /// shove must be refused WrongAngle on the dominant hand (SocialHands.UpdateShove), with no kick, no stamina spent
    /// and no fall within the kick's delay. The ring sits on the host's torso, above the view at this pitch: the sound and
    /// the haptic carry the cue. A check on the level look (#406's bug) kicks here and fails the step.
    /// </summary>
    IEnumerator KickLookDown(Character c, Character host)
    {
        var grabbing = c.refs.grabbing;
        Face(host.Head);
        yield return Wait(0.3f);
        var eye = VRInput.HeadPosition;
        var level = LevelNow();
        yield return PitchHead(eye, level, 0f, KickLookDownPitch, 0.4f);
        yield return ShoveReady();
        // The character's look follows the headset a frame or more late.
        yield return WaitFor(
            () =>
            {
                KickGeometry(c, host, out float p, out _, out _);
                return p > grabbing.kickAngle + KickConeMargin;
            },
            1f
        );
        KickGeometry(c, host, out float pitched, out float flat, out float distance);
        string geo = KickGeometryNote(c, host);
        if (
            pitched <= grabbing.kickAngle + KickConeMargin
            || flat >= grabbing.kickAngle - KickConeMargin
            || distance >= grabbing.kickDistance - 0.05f
        )
        {
            SetupFailed(
                "looking down at the standing host does not tell the two looks apart: " + geo
            );
            yield break;
        }
        float stamina = c.data.currentStamina;
        float mark = CueMark();
        float fall = host.data.fallSeconds;
        bool kicked = false;
        bool fell = false;
        yield return ShovePush(0f);
        // Past the kick's delay (CharacterGrabbing.cs:27, :206), where a kick's fall would land.
        for (float end = Now + grabbing.kickDelay + 0.6f; Now < end; )
        {
            kicked |= c.data.isKicking;
            float f = host.data.fallSeconds;
            fell |= f > fall + 0.01f;
            fall = f;
            yield return null;
        }
        if (kicked || fell)
        {
            Fail(
                $"the shove looking {KickLookDownPitch:0} deg down at the standing host {(kicked ? "kicked" : "made them fall")}, where the game's kick misses: {geo}"
            );
            yield break;
        }
        yield return ExpectCue(
            VRInput.LeftHanded,
            DenyReason.WrongAngle,
            mark,
            within: 1.5f,
            seen: false
        );
        if (!stepOk)
        {
            failNote += "; " + geo;
            yield break;
        }
        if (c.data.currentStamina < stamina - 0.05f)
        {
            Fail(
                F(
                    $"the refused shove spent stamina: {stamina:0.00} to {c.data.currentStamina:0.00}; {geo}"
                )
            );
            yield break;
        }
        kickNote = F(
            $"looking {KickLookDownPitch:0} deg down at the standing host: WrongAngle, no kick, stamina {stamina:0.00} to {c.data.currentStamina:0.00} ({geo})"
        );
        yield return PitchHead(eye, level, KickLookDownPitch, 0f, 0.4f);
        ReleaseHead();
    }

    /// <summary>
    /// #406, a look down at a friend lying below: after the level kick, the host is asked to pass out
    /// (<see cref="MpRequest.PassOut"/>), A is warped onto the lip of a <see cref="KickStepMin"/>-<see cref="KickStepMax"/>
    /// m step (<see cref="LedgeSpot"/>) and the host to its foot under the face, A faces their torso and pitches
    /// the head down along the line from its own centre to theirs, more than the game's cone under the level. The game
    /// kicks along that pitched look (CharacterGrabbing.cs:212-219), so the shove, pushed down at them, must kick, and the
    /// host must fall (RPCA_Fall) within the kick's delay. A check on the level look (#406's bug) refuses it WrongAngle,
    /// and the step fails naming the refusal. The host stays passed out for <c>carry</c>.
    /// </summary>
    IEnumerator KickLowFriend(Character c, Character host)
    {
        var grabbing = c.refs.grabbing;
        // isKicking clears 1 s after the level kick (CharacterGrabbing.cs:95-101).
        yield return WaitFor(() => !c.data.isKicking, 1.5f);
        if (!host.data.fullyPassedOut)
        {
            yield return Ask(MpRequest.PassOut);
            if (AskFailed)
                yield break;
            yield return WaitFor(() => host.data.fullyPassedOut, 8f);
        }
        if (!host.data.fullyPassedOut || host.data.dead)
        {
            SetupFailed("the host did not pass out for the look down at a friend lying below");
            yield break;
        }
        // The level kick's own fall over, so a new one shows.
        yield return WaitFor(() => host.data.fallSeconds <= 0f, 2f);
        // Lying at the foot of a step with A on its lip: beside a friend on level ground A's centre stayed 0.9-1.5 m from
        // theirs, only 0.54-0.87 m lower, so the level look was 33-47 deg off them, inside the 55 deg cone, and the
        // step could not tell the pitched kick from the level one (dummy runs). A goes back by WarpHome after the step,
        // and the host to where it lay, for carry.
        var hostHome = host.Center;
        warpHome = c.Center;
        if (PhotonNetwork.IsMasterClient)
            bodyRestore += () =>
            {
                if (host != null)
                    SandboxActions.Warp(host, hostHome);
            };
        // Once more at another lip when A does not stand over the friend: the game's warps landed A 0.2-0.3 m off their
        // mark, at the lip's edge, and A went over it (2 of 43 dummy runs at 1.10). Where the two bodies are decides it,
        // never the look or the shove.
        Vector3? tried = null;
        string retried = "";
        for (int attempt = 0; attempt < 2; attempt++)
        {
            yield return KickLowStand(c, host, tried);
            if (!stepOk || stepSkip != null)
                yield break;
            if (kickStandBad == null || attempt > 0)
                break;
            tried = ledgeStand;
            retried = $"second lip, at the first {kickStandBad}; ";
            Plugin.Log.LogInfo("[mptest] kick-mode: " + retried + stepNote);
            ReleaseHead();
        }
        Note(retried + stepNote);
        float down = kickDown;
        KickGeometry(c, host, out float pitched, out float flat, out float distance);
        string geo = retried + F($"head {down:0} deg down; {KickGeometryNote(c, host)}");
        if (
            kickStandBad != null
            || pitched >= grabbing.kickAngle - KickConeMargin
            || flat <= grabbing.kickAngle + KickConeMargin
            || distance >= grabbing.kickDistance - 0.02f
        )
        {
            SetupFailed(
                "looking down at the host lying beside A does not tell the two looks apart: "
                    + (kickStandBad is { } bad ? bad + "; " : "")
                    + geo
            );
            yield break;
        }
        float mark = CueMark();
        float fall = host.data.fallSeconds;
        yield return ShovePush(KickLowPush);
        yield return WaitFor(() => c.data.isKicking, 1f);
        if (!c.data.isKicking)
        {
            bool refused = CueLog.Capture.Fired(
                VRInput.LeftHanded,
                DenyReason.WrongAngle,
                mark,
                out _
            );
            Fail(
                $"the shove looking down at the host lying below did not kick ({(refused ? "refused WrongAngle" : "no WrongAngle cue")}), where the game's kick lands: {geo}"
            );
            yield break;
        }
        bool fell = false;
        for (float end = Now + grabbing.kickDelay + 1f; Now < end && !fell; )
        {
            float f = host.data.fallSeconds;
            fell = f > fall + 0.01f;
            fall = f;
            yield return null;
        }
        if (!fell)
        {
            Fail(
                "kicked looking down at the host lying below, but they never fell (no RPCA_Fall within the kick's delay): "
                    + KickGeometryNote(c, host)
            );
            yield break;
        }
        kickNote = "looking down at the host lying below: kicked and they fell (" + geo + ")";
        yield return PitchHead(kickEye, kickLevel, down, 0f, 0.4f);
        ReleaseHead();
    }

    /// <summary>Why <see cref="KickLowStand"/> left A where the two looks cannot be told apart; null when it did not.</summary>
    string kickStandBad;

    /// <summary>The look <see cref="KickLowStand"/> ended in: the head's pitch (deg), and the eye and level view it is
    /// pitched from.</summary>
    float kickDown;
    Vector3 kickEye;
    Quaternion kickLevel;

    /// <summary><see cref="KickLowFriend"/>'s stand: A on a lip, not the one at <paramref name="tried"/>, the passed-out
    /// host at its foot, and A's head pitched down at them. Sets <see cref="kickStandBad"/>.</summary>
    IEnumerator KickLowStand(Character c, Character host, Vector3? tried)
    {
        var grabbing = c.refs.grabbing;
        kickStandBad = null;
        // A level floor 1 m out at its foot: on the 1.1 m crate lid the 0.97 runs found, a friend laid at the foot rolled
        // on to 1.2-4.7 m out and up to 2.8 m down (dummy runs).
        // Farther, then without the level floor, before a skip: the nearest such lip by the beach spawn was a luggage
        // lid, and the full run's luggage steps (vr.24, vr.82, vr.82b) had opened it, leaving none within 60 m.
        float floorOut = KickFloorOut,
            radius = LedgeRadius;
        yield return FindLedge(c, KickStepMin, KickStepMax, floorOut, radius, tried);
        if (!ledgeFound && tried != null)
            // No other near: the same lip again, the warp may land better.
            yield return FindLedge(c, KickStepMin, KickStepMax, floorOut, radius);
        if (!ledgeFound)
        {
            radius = KickFarRadius;
            yield return FindLedge(c, KickStepMin, KickStepMax, floorOut, radius);
        }
        if (!ledgeFound)
        {
            floorOut = 0f;
            radius = LedgeRadius;
            yield return FindLedge(c, KickStepMin, KickStepMax, floorOut, radius);
        }
        // Searched already: a second sweep took 5 s of the step's 75 at the rig's frame rate.
        yield return LedgeSpot(c, KickStepMin, KickStepMax, floorOut, radius, search: false);
        if (!stepOk || stepSkip != null)
            yield break;
        // Against the face, not the hang point's 0.3 m off it: from there the level look was 58 deg off a friend 1.74 m
        // under A, short of the cone and its margin (dummy run at 1.10).
        if (
            !Physics.Raycast(
                ledgeHang - ledgeOutward * KickStepIn,
                Vector3.down,
                out var foot,
                KickStepMax + 1f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            SetupFailed("no ground at the foot of the step under its face");
            yield break;
        }
        // Laid again once if it rolled off the foot: one dummy run at 1.10 found the friend 2.2 m out after the settle.
        for (int lay = 0; lay < 2; lay++)
        {
            yield return HostTo(foot.point + Vector3.up * 0.3f, optional: false);
            if (AskFailed)
                yield break;
            float settled = 0f;
            yield return WaitFor(
                () =>
                {
                    settled =
                        !host.warping && host.data.avarageVelocity.magnitude < 0.3f
                            ? settled + Time.unscaledDeltaTime
                            : 0f;
                    return settled >= 0.5f;
                },
                4f
            );
            if (FlatDistance(host.Center, foot.point) <= KickFootRoll)
                break;
        }
        // To the lip's edge if the level look still meets the friend inside the cone and its margin: from 0.3 m behind it
        // the friend lay 1.1-1.3 m out on the level, 58 deg under A's level look (dummy runs at 0.97). Bounded by the lip's
        // top edge, probed ahead, so A stays on top: a fixed 0.5 m left A 1.2-1.4 m from a friend 1.8 m under it on the
        // 1.1 m crate lid the 0.97 runs found, and the face half way down that lid stands further out than its top edge.
        var under = host.Center - c.Center;
        float levelWant =
            -under.y / Mathf.Tan((grabbing.kickAngle + KickConeMargin + 2f) * Mathf.Deg2Rad);
        var dir = Flat(under);
        // Taken whenever the friend lies below, not only past the cone: a friend on the cone's own edge (0.86 m out,
        // 0.86 m wanted) got no step, and the turn to face them moved A's centre so the level look read 59 deg.
        float room = 0f,
            want = 0f;
        var before = c.Center;
        if (-under.y > 0f)
        {
            room = EdgeAhead(c.Center, dir, ledgeStand.y) - KickEdgeKeep;
            // Toward the band's middle, bounded by the edge; the look's own correction below takes up the drift.
            want = Mathf.Clamp(LevelOf(under) - KickLevelFor(-under.y), 0f, Mathf.Max(0f, room));
            yield return KickStandAt(c, c.Center + dir * want);
            if (!stepOk || stepSkip != null)
                yield break;
        }
        under = host.Center - c.Center;
        Note(
            F(
                $"edge step {want:0.00} m of {room:0.00} m room, moved {FlatDistance(before, c.Center):0.00} m; A {EdgeAhead(c.Center, dir, ledgeStand.y):0.00} m from the lip's edge, the friend {LevelOf(under):0.00} m out and {-under.y:0.00} m under (wanted within {levelWant:0.00} m out)"
            )
        );
        Face(HostPart(host, BodypartType.Torso));
        yield return Wait(0.3f);
        // The level kick spent the whole bar (CharacterGrabbing.cs:199-201), and a shove is refused without stamina
        // (SocialIntent.Shove, the game's own press :104): the game regrows it 2 s after an empty bar (Character.cs:1328).
        yield return WaitFor(() => c.infiniteStam || c.data.currentStamina > 0.1f, 6f);
        if (!c.infiniteStam && c.data.currentStamina <= 0.1f)
        {
            SetupFailed(
                F($"stamina did not come back after the level kick ({c.data.currentStamina:0.00})")
            );
            yield break;
        }
        // Pitched, then measured and stepped once toward the band if it moved out: turning to face the friend and
        // pitching the head moved A's centre 0.28 m, so a friend at 63 deg read 57 at the look (1.10), and walking to
        // the edge put another 78-95 deg under A, past the shove's 50-70 deg (no kick).
        for (int pass = 0; pass < 2; pass++)
        {
            var to = host.Center - c.Center;
            kickDown = Mathf.Min(80f, Mathf.Atan2(-to.y, LevelOf(to)) * Mathf.Rad2Deg);
            kickEye = VRInput.HeadPosition;
            kickLevel = LevelNow();
            yield return PitchHead(kickEye, kickLevel, 0f, kickDown, 0.4f);
            yield return ShoveReady();
            yield return WaitFor(
                () =>
                {
                    KickGeometry(c, host, out float p, out _, out _);
                    return p < grabbing.kickAngle - KickConeMargin;
                },
                1f
            );
            to = host.Center - c.Center;
            float now = Mathf.Atan2(-to.y, LevelOf(to)) * Mathf.Rad2Deg;
            if (now <= grabbing.kickAngle + KickConeMargin)
                kickStandBad = F($"the friend lay {now:0} deg under A");
            else if (to.magnitude >= grabbing.kickDistance - 0.02f)
                kickStandBad = F($"the friend lay {to.magnitude:0.00} m from A");
            else
                kickStandBad = null;
            if (pass > 0 || (now >= KickDownLow && now <= KickDownHigh))
                break;
            float move = LevelOf(to) - KickLevelFor(-to.y);
            var way = Flat(to);
            if (move > 0f)
                move = Mathf.Min(
                    move,
                    Mathf.Max(0f, EdgeAhead(c.Center, way, ledgeStand.y) - KickEdgeKeep)
                );
            if (Mathf.Abs(move) < 0.05f)
                break;
            // With A's centre past the friend's, the step back from them led out over the drop (dummy run at 1.10).
            if (EdgeAhead(c.Center + way * move, way, ledgeStand.y) <= 0f)
            {
                kickStandBad = "A's step to the friend led off the lip";
                break;
            }
            ReleaseHead();
            yield return KickStandAt(c, c.Center + way * move);
            if (!stepOk || stepSkip != null)
                yield break;
            Face(HostPart(host, BodypartType.Torso));
            yield return Wait(0.3f);
        }
    }

    /// <summary>How long (s) A carries the host, grips open and standing, before putting them down: a player walks
    /// off with a friend, so a carry the game ends at once (MP run 13: 1 ms) fails.</summary>
    const float MpCarryHold = 2f;

    /// <summary>Where (m, level) the carry's walk to the lying host stops: past half a body's length from its centre.</summary>
    const float MpCarryWalkStop = 1.2f;

    /// <summary>
    /// carry: the host is passed out and stays out (statuses at 1 or more; under 1 the game wakes them 3 s after passing
    /// out, Character.HandlePassedOut :574-579, and a carried friend who wakes is dropped, CharacterCarrying.Update
    /// :29-31). A stoops to the body on the ground (<see cref="ReachDown"/>, a player squats; standing it is 1.3 m of
    /// arm) and both hands on it lift them (CharacterInteractible.Interact :114-124, RPCA_StartCarry,
    /// CharacterCarrying.cs:56). A worn pack drops at their torso (:59-67), where the game shows it. A stands, grips
    /// open, and the host stays carried for <see cref="MpCarryHold"/>; then a grip on the carried host drops them
    /// (Interact :116-119).
    /// </summary>
    IEnumerator MpCarry()
    {
        var c = Character.localCharacter;
        var host = Host();
        if (host != null && !host.data.fullyPassedOut && !host.data.dead)
        {
            yield return Ask(MpRequest.PassOut);
            if (AskFailed)
                yield break;
            yield return WaitFor(() => host.data.fullyPassedOut, 8f);
        }
        if (
            host == null
            || !host.data.fullyPassedOut
            || host.data.dead
            || host.data.carrier != null
        )
        {
            Fail("setup failed: the host is not passed out (pass-out request had no effect)");
            yield break;
        }
        // The owner's statuses reach A by SyncStatusesRPC (CharacterAfflictions.cs:1107).
        var statuses = host.refs.afflictions;
        yield return WaitFor(() => statuses.statusSum >= 1f, 2f);
        if (statuses.statusSum < 1f)
        {
            Fail(
                "setup failed: "
                    + F(
                        $"the host's statuses sum {statuses.statusSum:0.00}, under 1: the game wakes them 3 s after passing out"
                    )
            );
            yield break;
        }
        // Short of the body: the walk aims at its centre, and the stand beside it below does the rest.
        yield return ToHost(MpCarryWalkStop);
        if (!stepOk || stepSkip != null)
            yield break;
        Plugin.Log.LogInfo(
            F(
                $"[mptest] carry: A {c.Center}, the host's hip {HostPart(host, BodypartType.Hip)}, head {HostPart(host, BodypartType.Head)}"
            )
        );
        int steps = 0;
        yield return BesideBody(host, n => steps = n);
        var eyeAt = VRRig.Instance.Head.position;
        var stand = F(
            $"{steps} step(s) beside the body; torso {FlatDistance(eyeAt, HostPart(host, BodypartType.Torso)):0.00} m and hip {FlatDistance(eyeAt, HostPart(host, BodypartType.Hip)):0.00} m from the eye on the level"
        );
        bool pack = c.player != null && !c.player.backpackSlot.IsEmpty();
        yield return ReachDown(true, () => HostPart(host, BodypartType.Torso), 0.6f);
        yield return ReachDown(false, () => HostPart(host, BodypartType.Hip), 0.5f);
        var over = OverReach(true) ?? OverReach(false);
        if (over != null)
        {
            SetupSkip("stooped to the lying host, " + over + "; " + stand);
            yield break;
        }
        string nudge = "";
        if (SocialConfig.Instance.CarryBothHands)
        {
            yield return CarryNudgeHeld(host, s => nudge = s);
            if (!stepOk)
                yield break;
        }
        Script(true).Grip = Script(false).Grip = 1f;
        float hold = GameTiming.InteractSeconds(host.refs.interactible, c);
        float liftEnd = Now + GameTiming.Budget(hold, 1f);
        int startsBefore = SocialHands.CarryStarts;
        while (Now < liftEnd && c.data.carriedPlayer != host)
        {
            if (c.data.carriedPlayer == null && SocialHands.CarryStarts > startsBefore)
            {
                Fail(CarryEnded("lifted then dropped at once", host, pack));
                yield break;
            }
            yield return null;
        }
        if (c.data.carriedPlayer != host)
        {
            Fail(
                F(
                    $"the host was not lifted (host fully passed out {host.data.fullyPassedOut}, lifts {SocialHands.CarryStarts - startsBefore})"
                )
            );
            yield break;
        }
        // Lifted: the hands let go and A stands up with the host on its back, as a player walks off.
        Script(true).Grip = Script(false).Grip = 0f;
        float carriedFrom = Now;
        var rise = StandUp(true);
        while (c.data.carriedPlayer == host && rise.MoveNext())
            yield return rise.Current;
        while (Now - carriedFrom < MpCarryHold && c.data.carriedPlayer == host)
            yield return null;
        if (c.data.carriedPlayer != host)
        {
            Fail(
                CarryEnded(
                    F($"the host fell off {Now - carriedFrom:0.00} s after the lift"),
                    host,
                    pack
                )
            );
            yield break;
        }
        yield return PeerShot("on-back");
        // The carried body rides the shoulder: the hand goes to whichever of its parts is nearest the eye, capped at
        // a player's reach (MP run 24: aimed at the torso 0.78 m out, past reach). A grip on any part of the carried
        // friend puts them down (SocialHands: carried by me is an interact on the body).
        yield return MoveTo(
            false,
            () => CapToReach(NearestPartTo(host, VRRig.Instance.Head.position)),
            0.4f
        );
        over = OverReach(false);
        if (over != null)
        {
            Fail("putting the carried host down: " + over);
            yield break;
        }
        Script(false).Grip = 1f;
        yield return Until(
            () => c.data.carriedPlayer == null,
            GameTiming.Budget(hold, 1f),
            "the host was not put down"
        );
        Script(false).Grip = 0f;
        if (stepOk)
            stepNote = F(
                $"{nudge}stooped, lifted{(pack ? ", pack dropped" : "")}, carried {MpCarryHold:0.#} s standing, put down"
            );
    }

    /// <summary>
    /// dummy.carry's one-hand leg (#403 F47): the left hand alone on the lying host, which <c>CarryBothHands</c> does
    /// not lift, gets the "other hand goes here" ring at the free hand after 0.6 s (SocialHands.NudgeCarry). Here the
    /// step shows its own coach on the free hand 0.3 s in, so the cue budget (<see cref="DenyGate.SameSeconds"/>,
    /// 0.9 s per reason and hand) holds the nudge back when it first asks: it must still show once the budget allows.
    /// The left hand then opens; <paramref name="note"/> gets what was seen.
    /// </summary>
    IEnumerator CarryNudgeHeld(Character host, Action<string> note)
    {
        var c = Character.localCharacter;
        var social = SocialHands.Instance;
        Script(true).Grip = 1f;
        yield return Until(
            () => social.CarryGrip(true),
            1f,
            "could not set up: the left hand alone on the host is no carry grip"
        );
        if (!stepOk)
            yield break;
        float gripAt = CueLog.Now;
        yield return Wait(0.3f);
        var free = VRRig.Instance.RightHand.position;
        bool blocker = Affordance.Inform(false, free, DenyReason.Coach, DenyHint.At(free));
        float blockedAt = CueLog.Now;
        // The capture stamps the blocker with this frame's clock: a mark taken in it would count the blocker itself.
        yield return null;
        float mark = CueMark();
        if (!blocker || !social.CarryGrip(true) || c.data.carriedPlayer == host)
        {
            Fail(
                F(
                    $"could not set up: the step's own coach on the free hand shown {blocker}, the left hand still a carry grip {social.CarryGrip(true)}, lifted {c.data.carriedPlayer == host}"
                )
            );
            yield break;
        }
        yield return ExpectCue(false, DenyReason.Coach, mark, 2.5f, seen: false);
        Script(true).Grip = 0f;
        if (!stepOk)
        {
            failNote =
                "the one-hand carry nudge never showed after the cue budget held it back: "
                + failNote;
            yield break;
        }
        // Shown once the budget let it (0.9 s after the blocker), having first asked 0.6 s into the grip, inside the
        // budget's hold. Sooner, or much later, and the nudge was never held back.
        float shownAt = CueLog.Capture.Hand(false).ReasonAt;
        float after = shownAt - blockedAt;
        var seen = F(
            $"one hand alone: the nudge shown {after:0.00} s after the step's own coach, {shownAt - gripAt:0.00} s after the grip ({cueNote}); "
        );
        if (after < DenyGate.SameSeconds - 0.1f || after > DenyGate.SameSeconds + 0.5f)
        {
            Fail("could not set up: the cue budget never held the nudge back: " + seen);
            yield break;
        }
        note(seen);
        yield return Wait(0.5f);
    }

    /// <summary>How near (m, level) the eye may stand to the lying body's torso or hip in <see cref="BesideBody"/>.</summary>
    const float BesideBodyClear = 0.3f;

    /// <summary>A lying body stretches out from its centre, and walking at its middle runs into the body itself (MP run 23:
    /// the steps in stalled and the hip lay 0.77 m out). Stands beside it instead: 0.4 m off the torso-hip line on A's
    /// side, facing the body, so a squat reaches both. Up to three tries, each bounded; <paramref name="steps"/> gets how
    /// many were taken.</summary>
    IEnumerator BesideBody(Character host, Action<int> steps)
    {
        var c = Character.localCharacter;
        int taken = 0;
        for (int i = 0; i < 3; i++)
        {
            var eye = VRRig.Instance.Head.position;
            var torso = HostPart(host, BodypartType.Torso);
            var hip = HostPart(host, BodypartType.Hip);
            var mid = (torso + hip) * 0.5f;
            // Beside the body, not over it: in MP round c1u the stand ended with the eye 0.13 m from the hip, and the
            // torso moved 0.5 m from under the stoop while the hand followed it, 1.04 m from the eye.
            float toTorso = FlatDistance(eye, torso);
            float toHip = FlatDistance(eye, hip);
            if (
                toTorso <= 0.55f
                && toHip <= 0.55f
                && toTorso >= BesideBodyClear
                && toHip >= BesideBodyClear
            )
                break;
            var axis = hip - torso;
            axis.y = 0f;
            var side =
                axis.sqrMagnitude > 1e-4f
                    ? Vector3.Cross(Vector3.up, axis.normalized)
                    : Flat(c.Center - mid);
            if (Vector3.Dot(side, c.Center - mid) < 0f)
                side = -side;
            var spot = mid + side * 0.4f;
            taken++;
            // A straight walk: the spot is within a step or two, and a 3 m detour round the body (MpWalkAround) carried A
            // away from it, at 2.3 m/s three times over, and left the eye 0.7-0.8 m off (dummy run at 1.10).
            var from = c.Center;
            yield return MpWalkBounded(() => spot, 0.15f, 4f);
            Face(mid);
            yield return Wait(0.3f);
            Plugin.Log.LogInfo(
                F(
                    $"[mptest] beside the body, try {taken}: spot {FlatDistance(from, spot):0.00} m off, ended {FlatDistance(c.Center, spot):0.00} m from it; eye {FlatDistance(VRRig.Instance.Head.position, torso):0.00} m from the torso, {FlatDistance(VRRig.Instance.Head.position, hip):0.00} m from the hip"
                )
            );
        }
        steps(taken);
    }

    /// <summary>The HandReach (m) carry-pack stages at: the top of the setting's range (SocialConfig.cs:58-66). At the
    /// default 0.2 the pack's pick and the body's are 0.07-0.13 m apart on a lying wearer (#407).</summary>
    const float MpCarryPackReach = 0.4f;

    /// <summary>How far (m) inside the cone behind the host's pack (Core WornPackPick.BehindRoom, along the pack's facing)
    /// carry-pack puts the left hand's spot:
    /// the hand lands up to about 0.1 m off its scripted spot, and a hand ahead of the centre is no pack pick (rig run:
    /// a 0.03 m margin gripped 0.04 m ahead and the pick never saw the pack).</summary>
    const float MpCarryPackBehind = 0.1f;

    /// <summary>The level distances (m) carry-pack tries for its stand from the left hand's spot, nearest first: a full
    /// stoop (<see cref="MaxStoop"/>) at world scale 1.10 leaves the eye about 0.65 m over the floor, so a spot at the
    /// floor is within a player's 1 m only up to about 0.55 m out (rig runs: 0.62-0.80 m out was past reach).</summary>
    static readonly float[] MpCarryPackStands = [0.3f, 0.4f, 0.5f, 0.6f, 0.7f];

    /// <summary>How far (m) inside both picks' radii carry-pack's spot stays: the rig's hand lands within about 0.01 m
    /// of its scripted spot once the stand holds still (rig runs), and the body settles a little more.</summary>
    const float MpCarryPackInside = 0.05f;

    /// <summary>The grid step (m) of carry-pack's search for its spot round the trunk.</summary>
    const float MpCarryPackGrid = 0.04f;

    /// <summary>
    /// The left hand's spot for carry-pack, in the torso's frame so it rides the body: a high point within the pack
    /// pick's margin of the drawn pack (SocialHands.PackGap, #411) and the Carry's reach of the trunk (torso, mid or
    /// hip) and <see cref="MpCarryPackBehind"/> inside the cone behind the pack's facing (Core WornPackPick.BehindRoom),
    /// each by <see cref="MpCarryPackInside"/>;
    /// null when none is. Of those, one nearer the pack's middle than any bone when there is one: there the pack would
    /// take the grip but for the #407 skip of a passed-out wearer (Core WornPackPick.BodyFirst gives the body a grip
    /// nearer its bones), so only that skip makes the hand the body's Carry. High, because a lower spot is past a full
    /// squat at world scale 1.10 (rig runs: spots 0.33-0.44 m under the floor). <paramref name="packFirst"/> says
    /// whether the spot is one the pack would take.
    /// </summary>
    static Vector3? PackSpot(
        Character host,
        BackpackOnBackVisuals pack,
        float reach,
        out bool packFirst
    )
    {
        var torso = host.refs.ragdoll.partDict[BodypartType.Torso].transform;
        // The cone's axis is the pack's facing, as the pick's (SocialHands.NearestPack) and the game's gate.
        var facing = pack.transform.forward;
        var centre = host.Center;
        var middle = SocialHands.PackMiddle(pack);
        float margin = SocialHands.PackMargin;
        var trunk = new List<Vector3>();
        foreach (var part in host.refs.ragdoll.partList)
            if (
                part != null
                && part.partType is BodypartType.Torso or BodypartType.Mid or BodypartType.Hip
            )
                trunk.Add(part.transform.position);
        // Every candidate is within reach of the trunk: the grid spans the trunk's box grown by the reach.
        var span = new Bounds(trunk[0], Vector3.zero);
        foreach (var t in trunk)
            span.Encapsulate(t);
        span.Expand(2f * reach);
        // Each candidate's margin: the least of its room inside the pack pick, inside the Carry's reach of the trunk
        // (only the trunk: the spot rides the torso, while a limb can flop away before the grip; rig runs: a spot 0.34 m
        // from the body read 0.53-0.61 m from it at the grip) and inside the cone behind the pack past MpCarryPackBehind.
        var ok = new List<(Vector3 At, float Margin, bool PackFirst)>();
        float top = float.NegativeInfinity;
        float topFirst = float.NegativeInfinity;
        for (float x = span.min.x; x <= span.max.x; x += MpCarryPackGrid)
        for (float y = span.min.y; y <= span.max.y; y += MpCarryPackGrid)
        for (float z = span.min.z; z <= span.max.z; z += MpCarryPackGrid)
        {
            var p = new Vector3(x, y, z);
            float body = float.MaxValue;
            foreach (var t in trunk)
                body = Mathf.Min(body, Vector3.Distance(t, p));
            if (reach - body < MpCarryPackInside)
                continue;
            float room = Mathf.Min(
                Mathf.Min(margin - SocialHands.PackGap(pack, p), reach - body),
                WornPackPick.BehindRoom(p.N(), centre.N(), facing.N()) - MpCarryPackBehind
            );
            if (room < MpCarryPackInside)
                continue;
            bool first = Vector3.Distance(p, NearestPartTo(host, p)) > Vector3.Distance(p, middle);
            ok.Add((p, room, first));
            top = Mathf.Max(top, p.y);
            if (first)
                topFirst = Mathf.Max(topFirst, p.y);
        }
        packFirst = topFirst > float.NegativeInfinity;
        if (packFirst)
            top = topFirst;
        // High, then roomy: of the points within MpCarryPackDrop of the highest, the one with the most margin. Highest
        // alone sat on the edge of the trunk's reach, and a 0.07 m settle took the hand out of it (rig run).
        Vector3? best = null;
        float bestMargin = float.NegativeInfinity;
        foreach (var (at, room, first) in ok)
        {
            if (first == packFirst && at.y >= top - MpCarryPackDrop && room > bestMargin)
            {
                bestMargin = room;
                best = at;
            }
        }
        return best is { } found ? torso.InverseTransformPoint(found) : null;
    }

    /// <summary>How far (m) under the highest carry-pack spot it may take a roomier one.</summary>
    const float MpCarryPackDrop = 0.2f;

    /// <summary>The least room (m, level) between carry-pack's stand and any part of the lying body: a stand over the
    /// body is shoved off it by the stoop (rig runs: the eye 0.01-0.18 m from the hip, A pushed 0.1-0.33 m back while
    /// stooping, the spot left 0.7-1.1 m out). Not 0.3: none of 64 stands out to 0.6 m was that clear of a body face down
    /// with its limbs spread (rig run).</summary>
    const float MpCarryPackClear = 0.25f;

    /// <summary>
    /// A stand on the ground at one of <see cref="MpCarryPackStands"/> from <paramref name="spot"/> on the level (16
    /// around each), clear of every part of the body by <see cref="MpCarryPackClear"/>, from which a full squat brings
    /// the spot nearest the eye, within <paramref name="reach"/>: <paramref name="squatEye"/> is the squatting eye's
    /// height over the ground it stands on (world m). Null when none is; <paramref name="needed"/> then gives the least
    /// eye-to-spot distance a clear stand had (rig runs: one ring at 0.4 m had no clear point, and a spot 0.45 m under the
    /// stand's ground was past reach from it).
    /// </summary>
    static Vector3? PackStand(
        Character host,
        Vector3 spot,
        float squatEye,
        float reach,
        out float needed,
        out string tally
    )
    {
        Vector3? best = null;
        needed = float.PositiveInfinity;
        int tried = 0;
        int clearOnes = 0;
        int grounded = 0;
        foreach (float ring in MpCarryPackStands)
        {
            for (int i = 0; i < 16; i++)
            {
                var p = spot + Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward * ring;
                tried++;
                float clear = float.MaxValue;
                foreach (var part in host.refs.ragdoll.partList)
                    if (part != null)
                        clear = Mathf.Min(clear, FlatDistance(p, part.transform.position));
                if (clear < MpCarryPackClear)
                    continue;
                clearOnes++;
                if (
                    !Physics.Raycast(
                        p + Vector3.up * 1.5f,
                        Vector3.down,
                        out var ground,
                        3f,
                        HelperFunctions.terrainMapMask,
                        QueryTriggerInteraction.Ignore
                    )
                )
                    continue;
                grounded++;
                float d = new Vector2(ring, ground.point.y + squatEye - spot.y).magnitude;
                if (d < needed)
                {
                    needed = d;
                    best = ground.point;
                }
            }
        }
        tally = F(
            $"{clearOnes} of {tried} stands clear of the body, {grounded} of those over ground"
        );
        return needed <= reach ? best : null;
    }

    /// <summary>
    /// carry-pack (#407): the host wears a pack (<see cref="HostWearsPack"/>), is moved onto open ground and is asked to
    /// pass out, tipped onto its face (<see cref="TopplePassedOut"/>). A is warped to a stand clear of the body
    /// (<see cref="PackStand"/>) and puts both hands on it: the right on the trunk part nearest the spot, the left on the spot
    /// <see cref="PackSpot"/> finds, inside the cone behind the host's pack and within the pack pick's margin of the pack as
    /// drawn (SocialHands.NearestPack, #411). That is the
    /// hand a worn pack used to take: it became an Interact on the pack, the pack's hold opened its panel or A's wheel,
    /// and nothing lifted. Now a passed-out wearer nobody carries is skipped there, so both hands are the body's Carry
    /// and must lift the host (RPCA_StartCarry, CharacterInteractible.Interact :114-124), with no pack hold, no pointed
    /// panel on the host and no backpack wheel on A from the grip to 1 s after the lift. Then a grip on the carried host
    /// puts them down, and they still wear their pack. SKIP when the left hand's spot cannot sit behind the pack
    /// within the pick's margin, where the old pick would not have taken the pack either. Before #411 the pick measured to
    /// the pack's pivot (BackpackPos, a child of the torso bone 0.69 m from it), which lies 0.5-0.6 m from every body
    /// part of a lying wearer, so the step stages at <see cref="MpCarryPackReach"/> (#407), where a hand on the body is in
    /// both picks; it still does, so the staging is unchanged. On the dummy,
    /// which shares A's <c>Player</c>, A wears the pack, so the dummy's back carries it (SocialHands.WearsPack), and the
    /// lift drops it (RPCA_StartCarry, CharacterCarrying.cs:59-67): whether the host still wears it is judged on B only.
    /// mp-check: B saw A lift it, nothing went into its pack, and it still wears it.
    /// </summary>
    /// <summary>How hard (m/s², <c>ForceMode.Acceleration</c>, applied for one physics step) each of carry-pack's pushes
    /// tips the friend's upper body forward as it passes out, its feet back at half that.</summary>
    const float MpCarryPackTopple = 200f;

    /// <summary>How many pushes, <see cref="MpCarryPackToppleEvery"/> apart: 0.4 s of 40 m/s² in all.</summary>
    const int MpCarryPackPushes = 4;

    const float MpCarryPackToppleEvery = 0.1f;

    /// <summary>
    /// The friend falls on its face, the pack up. Passed out it falls on its back, which buries the pack's pivot 0.45 m
    /// in the ground and leaves it ahead of the body's centre, so no point of the old pick lies behind the look within
    /// reach of the trunk, or none within a full squat (rig runs with the dummy left on its back: three of three
    /// SKIPped). The game's own push, <c>Character.AddForceToBodyPart</c> (Character.cs:2122-2134, an RPC to all): it
    /// moves the body on the client that owns it, the dummy here or a real B.
    /// </summary>
    static IEnumerator TopplePassedOut(Character host)
    {
        var forward = host.data.lookDirection_Flat.normalized;
        for (int i = 0; i < MpCarryPackPushes && host != null; i++)
        {
            foreach (var part in host.refs.ragdoll.partList)
            {
                if (part == null)
                    continue;
                if (part.partType is BodypartType.Head or BodypartType.Neck or BodypartType.Torso)
                    host.AddForceToBodyPart(part.Rig, forward * MpCarryPackTopple, Vector3.zero);
                else if (part.partType is BodypartType.Foot_L or BodypartType.Foot_R)
                    host.AddForceToBodyPart(
                        part.Rig,
                        -forward * (MpCarryPackTopple * 0.5f),
                        Vector3.zero
                    );
            }
            yield return Wait(MpCarryPackToppleEvery);
        }
    }

    IEnumerator MpCarryPack()
    {
        var c = Character.localCharacter;
        bool dummy = DummyFriend.Active;
        yield return FriendWearsPack();
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        if (host == null)
        {
            SetupSkip("no host");
            yield break;
        }
        // On open level ground first, as the feed steps do: the stand and the squat below are measured from the ground the
        // body lies on (rig runs: the body on a slope 0.45-0.67 m off A's floor, and A's walk to its stand stuck).
        yield return Guard(HostOnOpenGround("carry-pack"), Now + 30f, _ => { });
        if (!host.data.fullyPassedOut && !host.data.dead)
        {
            yield return Ask(MpRequest.PassOut);
            if (AskFailed)
                yield break;
            yield return TopplePassedOut(host);
            yield return WaitFor(() => host.data.fullyPassedOut, 8f);
        }
        if (!host.data.fullyPassedOut || host.data.dead || host.data.carrier != null)
        {
            Fail("setup failed: the host is not passed out (pass-out request had no effect)");
            yield break;
        }
        // Under 1 the game wakes them 3 s after passing out (Character.HandlePassedOut :574-579), as in carry.
        yield return WaitFor(() => host.refs.afflictions.statusSum >= 1f, 2f);
        var visuals =
            host.refs.backpackHandler != null
                ? host.refs.backpackHandler.activeBackpackVisuals
                : null;
        if (visuals == null || !SocialHands.WearsPack(host))
        {
            SetupSkip("the host wears no pack");
            yield break;
        }
        yield return ToHost(0.6f);
        if (!stepOk || stepSkip != null)
            yield break;
        // Staged at the top of HandReach, as before #411 when the pick measured to the pack's pivot, 0.5-0.6 m from any
        // part of a lying body: the pack's margin (WornPackPick.Margin) and the body's reach both grow with it.
        if (!Plugin.Settings.TryGetEntry<float>("Social", "HandReach", out var reachEntry))
        {
            Fail("setup failed: no Social.HandReach setting");
            yield break;
        }
        float reachWas = reachEntry.Value;
        bodyRestore += () => reachEntry.Value = reachWas;
        reachEntry.Value = MpCarryPackReach;
        float reach = SocialConfig.Instance.Reach;
        // The body still falls, slides or rolls for a moment after passing out: the spot is taken once the torso keeps
        // still and keeps its turn (rig run: a body on its side rolled on and took the spot 0.3 m off the hand).
        var torsoT = host.refs.ragdoll.partDict[BodypartType.Torso].transform;
        var torsoWas = torsoT.position;
        var turnWas = torsoT.rotation;
        for (float settleEnd = Now + 6f; Now < settleEnd; )
        {
            yield return Wait(0.3f);
            if (
                (torsoT.position - torsoWas).sqrMagnitude < 0.03f * 0.03f
                && Quaternion.Angle(torsoT.rotation, turnWas) < 3f
            )
                break;
            torsoWas = torsoT.position;
            turnWas = torsoT.rotation;
        }
        float packMargin = SocialHands.PackMargin;
        var spotLocal = PackSpot(host, visuals, reach, out bool packFirst);
        Vector3 PackSide() =>
            spotLocal is { } local
                ? host.refs.ragdoll.partDict[BodypartType.Torso].transform.TransformPoint(local)
                : SocialHands.PackMiddle(visuals);
        var at = PackSide();
        var vt = visuals.transform;
        Plugin.Log.LogInfo(
            F(
                $"[mptest] carry-pack: pack {vt.position} (parent {(vt.parent != null ? vt.parent.name : "none")}, local {vt.localPosition}), view {visuals.view.transform.position}, host centre {host.Center}, torso {HostPart(host, BodypartType.Torso)}, hip {HostPart(host, BodypartType.Hip)}, head {HostPart(host, BodypartType.Head)}, nearest part to the pack {NearestPartTo(host, vt.position)}, look {host.data.lookDirection_Flat}"
            )
        );
        float toPack = SocialHands.PackGap(visuals, at);
        // The Carry's pick takes the nearest body part within reach (SocialHands.NearestBody), not only the torso.
        float toBody = Vector3.Distance(at, NearestPartTo(host, at));
        float pivotToBody = Vector3.Distance(vt.position, NearestPartTo(host, vt.position));
        string where = F(
            $"HandReach {reach:0.00}, the torso's front {host.refs.ragdoll.partDict[BodypartType.Torso].transform.forward.y:0.00} up: the left hand's spot {toPack:0.00} m off the drawn pack (pick margin {packMargin:0.00}), {toBody:0.00} m from the body, {WornPackPick.BehindRoom(at.N(), host.Center.N(), visuals.transform.forward.N()):0.00} m inside the cone behind the pack, {(packFirst ? "nearer the pack's middle than any bone" : "nearer a bone than the pack's middle, where the body's grip goes first anyway")}; the pack's pivot {pivotToBody:0.00} m from the nearest body part"
        );
        if (spotLocal == null || toPack >= packMargin - 0.02f || toBody >= reach - 0.02f)
        {
            SetupSkip("no spot on the body behind the pack near it: " + where);
            yield break;
        }
        // Its own stand, not carry's BesideBody: within a squat's reach of the spot and clear of the body. The squat in
        // world metres: the rig's tracking-to-world factor from the standing eye, then a full squat (MaxStoop) and a
        // player's reach (MaxHandFromEye), with a 5% margin.
        var rigNow = VRRig.Instance;
        float perTracking =
            VRInput.HeadPosition.y > 0.5f
                ? (rigNow.Head.position.y - rigNow.Origin.position.y) / VRInput.HeadPosition.y
                : 1f;
        float squatEye = (VRInput.HeadPosition.y - MaxStoop) * perTracking;
        float squatReach = MaxHandFromEye * 0.95f * perTracking;
        var stand = PackStand(
            host,
            PackSide(),
            squatEye,
            squatReach,
            out float needed,
            out string tally
        );
        if (stand == null)
        {
            SetupSkip(
                F(
                    $"no stand clear of the body within a squat's reach of the spot: the best one {needed:0.00} m from the squatting eye, reach {squatReach:0.00} m (world), {tally}; "
                ) + where
            );
            yield break;
        }
        var standAt = stand.Value;
        float standRing = FlatDistance(standAt, PackSide());
        // Warped there, not walked beside the body. Turned to the stand's facing first and settled, so the eye's offset
        // from the body's centre is the one it keeps; then the body moves by what puts the eye on the stand. A second
        // warp takes what the first left over.
        Face(c.Center + Flat(PackSide() - standAt));
        yield return WaitStanceQuiet();
        string warps = "";
        for (int i = 0; i < 2 && FlatDistance(VRRig.Instance.Head.position, standAt) > 0.1f; i++)
        {
            var centreAt = c.Center + Flat0(standAt - VRRig.Instance.Head.position);
            centreAt.y = standAt.y;
            yield return MpWarp(
                c,
                CentreOver(c, centreAt + Vector3.up * 0.1f),
                "carry-pack's stand"
            );
            if (AskFailed)
                yield break;
            yield return WaitStanceQuiet();
            warps += F(
                $"{(warps.Length > 0 ? ", " : "")}{FlatDistance(VRRig.Instance.Head.position, standAt):0.00}"
            );
        }
        float spotOverGround = Physics.Raycast(
            PackSide() + Vector3.up * 1.5f,
            Vector3.down,
            out var underSpot,
            3f,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        )
            ? PackSide().y - underSpot.point.y
            : float.NaN;
        where += F(
            $"; the eye {FlatDistance(VRRig.Instance.Head.position, PackSide()):0.00} m from the spot on the level (stand ring {standRing:0.00}, the eye off the stand after each warp {(warps.Length > 0 ? warps : "none")} m), the spot {spotOverGround:0.00} m over the ground"
        );
        // The right hand goes on the trunk part nearest the spot, so both hands share one stoop (rig run: the body part
        // nearest the eye lay 1.21 m out once the stoop had moved the eye).
        var spotNow = PackSide();
        Transform nearPart = null;
        foreach (var part in host.refs.ragdoll.partList)
            if (
                part != null
                && part.partType is BodypartType.Torso or BodypartType.Mid or BodypartType.Hip
                && (
                    nearPart == null
                    || (part.transform.position - spotNow).sqrMagnitude
                        < (nearPart.position - spotNow).sqrMagnitude
                )
            )
                nearPart = part.transform;
        // The higher point first: the last ReachDown sets the stoop, and the lower point needs the deeper one (rig runs:
        // the hip's stoop raised the head off a spot on the ground, and a spot at the waist of a body face down left the
        // head too high for the hand on the hip).
        Vector3 RightAt() => nearPart != null ? nearPart.position : host.Center;
        if (RightAt().y < PackSide().y)
        {
            yield return ReachDown(true, PackSide, 0.6f);
            yield return ReachDown(false, RightAt, 0.5f);
        }
        else
        {
            yield return ReachDown(false, RightAt, 0.5f);
            yield return ReachDown(true, PackSide, 0.6f);
        }
        // Both hands onto their points again as they are now: the body can still give a little under the first hand.
        yield return MoveTo(false, RightAt, 0.2f);
        yield return MoveTo(true, PackSide, 0.2f);
        var over = OverReach(true) ?? OverReach(false);
        if (over != null)
        {
            SetupSkip("stooped to the lying host, " + over + "; " + where);
            yield break;
        }
        // Where the grip reads the hand (PhysicalInteraction.OnGripPress, the rig's hand): only a hand the pack's pick
        // would take but for the passed-out skip (SocialHands.NearestPack) can show the fix, so any other is no case.
        var hand = VRRig.Instance.LeftHand.position;
        float handToPack = SocialHands.PackGap(visuals, hand);
        float handBehind = WornPackPick.BehindRoom(hand.N(), host.Center.N(), vt.forward.N());
        float handToBody = Vector3.Distance(hand, NearestPartTo(host, hand));
        where += F(
            $"; the left hand at the grip {handToPack:0.00} m off the drawn pack, {handToBody:0.00} m from the body, {handBehind:0.00} m inside the cone behind the pack"
        );
        if (handToPack >= packMargin || handBehind <= 0f || handToBody >= reach)
        {
            SetupSkip("the left hand is not where both picks take it: " + where);
            yield break;
        }
        var panel = Panels.Panel(Inventory.PackPanel.PointedPanel);
        bool held = false;
        bool opened = false;
        bool wheel = false;
        bool leftCarry = false;
        void Watch()
        {
            // The fix itself: the hand by the pack is the body's Carry, not an Interact on the pack (SocialHands.Find).
            leftCarry |= SocialHands.Instance.CarryGrip(true);
            held |=
                Interaction.instance != null
                && Interaction.instance.currentHeldInteractible is BackpackOnBackVisuals;
            opened |= panel.Open && panel.Wearer == host;
            wheel |= c.data.usingBackpackWheel;
        }
        Script(true).Grip = Script(false).Grip = 1f;
        float hold = GameTiming.InteractSeconds(host.refs.interactible, c);
        for (
            float end = Now + GameTiming.Budget(hold, 1f);
            Now < end && c.data.carriedPlayer != host;

        )
        {
            Watch();
            yield return null;
        }
        bool lifted = c.data.carriedPlayer == host;
        for (float end = Now + 1f; Now < end; )
        {
            Watch();
            yield return null;
        }
        string seen = F(
            $"pack hold {held}, panel on the host {opened}, A's wheel {wheel}; {where}"
        );
        if (!leftCarry)
        {
            // Before the fix the pack took this hand; the game's own head ray may still lift the body (a pack it finds
            // past 110 deg of its facing is no interact, SocialPatches.Raycasts), so the lift alone does not show it.
            Fail(
                "the left hand by the pack never became the body's Carry, so the pack took it: "
                    + seen
            );
            yield break;
        }
        if (!lifted)
        {
            Fail("the two hands on the passed-out pack wearer did not lift them: " + seen);
            yield break;
        }
        if (held || opened || wheel)
        {
            Fail("the lift also took the host's pack: " + seen);
            yield break;
        }
        // Put down as carry does: grips open, A stands, a grip on the carried host drops them (Interact :116-119).
        Script(true).Grip = Script(false).Grip = 0f;
        var rise = StandUp(true);
        while (c.data.carriedPlayer == host && rise.MoveNext())
            yield return rise.Current;
        if (c.data.carriedPlayer == host)
        {
            yield return MoveTo(
                false,
                () => CapToReach(NearestPartTo(host, VRRig.Instance.Head.position)),
                0.4f
            );
            Script(false).Grip = 1f;
            yield return Until(
                () => c.data.carriedPlayer == null,
                GameTiming.Budget(hold, 1f),
                "the host was not put down"
            );
            Script(false).Grip = 0f;
        }
        if (!stepOk)
            yield break;
        // On the dummy the lift drops A's pack, which is also the dummy's (RPCA_StartCarry, CharacterCarrying.cs:59-67).
        if (dummy)
            stepNote = "lifted the passed-out dummy with a hand at the pack on its back; " + seen;
        else if (!SocialHands.WearsPack(host))
            Fail("the host lost its pack to the lift: " + seen);
        else
            stepNote = "lifted the passed-out pack wearer with a hand at their pack; " + seen;
    }

    /// <summary>Why a carry ended early, from the game's own drop paths: the carried friend woke or died, or the carrier
    /// went down (CharacterCarrying.Update :28-32), or the backpack slot was picked (CharacterItems.cs:459-462, :821).</summary>
    static string CarryEnded(string what, Character host, bool pack)
    {
        var c = Character.localCharacter;
        var slot = c.refs.items.currentSelectedSlot;
        return F(
            $"{what}: host fully passed out {host.data.fullyPassedOut} (statuses {host.refs.afflictions.statusSum:0.00}), dead {host.data.dead}, A down {c.data.fullyPassedOut}, A slot {(slot.IsSome ? slot.Value.ToString(CultureInfo.InvariantCulture) : "none")}, A wore a pack {pack}, interact held {c.input.interactIsPressed}"
        );
    }

    /// <summary>Each of the three spots behind the host gets this long to walk to (MP run 11: three unbounded walks ran
    /// the step past 40 s).</summary>
    const float MpPackWalkSeconds = 8f;

    /// <summary>The pack step's budget from its parts: the host asked to wear a pack (an ack within 5 s, the slot within
    /// 3 s), the settle (recentre about 4 s, stillness up to 6 s, a slope
    /// walk), freeing the hands (about 3 s), three bounded walks, turning and reaching (about 1 s), the hold check
    /// (2 s) and a step back from the pack (a warp about 4 s, the settle up to 6 s), with a margin.</summary>
    const float MpPackBudget = 8f + 14f + 3f + 3 * (MpPackWalkSeconds + 0.3f) + 1f + 2f + 10f + 8f;

    /// <summary>A vanilla host never wears a pack (MP run 12, #94): ask B to put one on (<see cref="MpRequest.WearPack"/>)
    /// and wait until A's copy of B's backpack slot shows it (Player.AddItem syncs it, Player.cs:113-114). Under
    /// <c>-mprole a-host</c> A, the master, first spawns the pack beside B (<see cref="MpSpawnPackBy"/>), and B wears
    /// it (Observer.cs <c>WearPack</c>).</summary>
    IEnumerator HostWearsPack()
    {
        var host = Host();
        if (host == null || SocialHands.WearsPack(host))
            yield break;
        if (MpAHosts)
        {
            if (!MpSpawnPackBy(host, out var spawnNote))
            {
                Fail("setup failed: " + spawnNote);
                yield break;
            }
            // B's copy of the room item arrives over the network before B can find it, and can take longer: asked twice.
            yield return Wait(0.5f);
            yield return Ask(MpRequest.WearPack, optional: true);
            if (AskFailed)
                yield return Wait(1.5f);
        }
        if (!MpAHosts || AskFailed)
            yield return Ask(MpRequest.WearPack);
        if (AskFailed)
            yield break;
        yield return WaitFor(() => host == null || SocialHands.WearsPack(host), 3f);
        if (host != null && !SocialHands.WearsPack(host))
            Fail("setup failed: the host wears no pack after the request");
    }

    /// <summary>The friend wears a pack: B is asked (<see cref="HostWearsPack"/>). The dummy shares A's Player
    /// (DummyFriend), so A's worn pack is the one on its back (SocialHands.WearsPack): A puts one on, taken off again
    /// after the step.</summary>
    IEnumerator FriendWearsPack()
    {
        if (!DummyFriend.Active)
        {
            yield return HostWearsPack();
            yield break;
        }
        var c = Character.localCharacter;
        if (c.player != null && c.player.backpackSlot.IsEmpty())
            bodyRestore += () =>
            {
                if (c != null && c.player != null)
                    c.player.EmptySlot(Optionable<byte>.Some(3));
            };
        yield return MpWearOwnPack();
    }

    /// <summary>pack: the host's worn pack, gripped from behind while A looks away; the hold starts
    /// (BackpackOnBackVisuals.IsConstantlyInteractable, :152) because the look check follows the hand. With
    /// <c>Inventory.PackPanel</c> on, the finished hold (<c>Interact_CastFinished</c>, :162) opens A's pointed panel on
    /// the host's pack (<see cref="Inventory.PackPanel.OpenFor"/>): nothing comes off the host and A's wheel never
    /// opens. mp-check: B still wears its pack and nothing went in.</summary>
    IEnumerator MpPack()
    {
        yield return FriendWearsPack();
        if (!stepOk || stepSkip != null)
            yield break;
        // On open level ground first, as carry-pack and the feeds do: the step before it in the dummy block
        // (vr.420-reach-out-ledge) leaves the host on a ledge 3.3 m over A, whose walk then stops at the wall 2 m short (#411).
        yield return Guard(HostOnOpenGround("pack"), Now + 30f, _ => { });
        var host = Host();
        var visuals =
            host != null && host.refs.backpackHandler != null
                ? host.refs.backpackHandler.activeBackpackVisuals
                : null;
        // The visuals component answers even with an empty backpack slot (SocialHands.WearsPack; MP run 13 "held" an
        // invisible pack on a host who had none).
        if (visuals == null || !SocialHands.WearsPack(host))
        {
            SetupSkip("the host wears no pack");
            yield break;
        }
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        yield return BehindHost(host);
        if (!mpBehind)
        {
            SetupSkip("no reachable spot behind the host");
            yield break;
        }
        // The pack's body middle as drawn, 0.35 m from its pivot at the lower rear edge, where the pick measured before #411.
        Vector3 Middle() => SocialHands.PackMiddle(visuals);
        Face(Middle());
        // Look away as a player can: vanilla needs the look within 110° of the pack's facing
        // (BackpackOnBackVisuals.cs:99-104). The body turns 45° away from that facing, which leaves the pack ahead of the
        // hand on the near side, and the head alone 75° further, a neck's turn (MP run 13 turned the whole body 150° and
        // reached behind its own back).
        // From the view Face just turned, not c.data.lookDirection: the character's look takes it up a frame or more
        // later, so the side came from the walk's heading and the turn went back toward the pack's facing (MP run 17:
        // about 123 deg off after facing the pack, 3 deg after turning 120 deg the wrong way).
        float Side() =>
            Vector3.SignedAngle(
                HelperFunctions.ZeroY(visuals.transform.forward),
                HelperFunctions.ZeroY(VRRig.Instance.Head.forward),
                Vector3.up
            );
        // Turning right puts the pack on the left.
        float side = Side();
        bool left = side >= 0f;
        // MP run 13: the spot behind left the pack 0.06 m past reach (vr.330); step in before turning away.
        yield return StepInToReach(left, Middle, Middle);
        // Not with the pack at A's own waist either: a hand in A's own belt slot, an empty one too, is A's and never the
        // friend's pack (Core WornPackPick.Yields). With the eye 0.2-0.3 m from the pack's middle the hand there was in one,
        // and the grip opened a suitcase (rig runs, #411).
        float eyeOff = FlatDistance(VRRig.Instance.Head.position, Middle());
        var away = Flat(VRRig.Instance.Head.position - Middle());
        if (
            eyeOff < MpPackEyeClear
            && Terrain(
                c.Center + away * (MpPackEyeClear - eyeOff) + Vector3.up * 0.5f,
                Vector3.down,
                3f,
                out var ground
            )
        )
        {
            yield return MpWarp(
                c,
                CentreOver(c, ground.point + Vector3.up * 0.1f),
                "a step back from the host's pack",
                near: 0f
            );
            if (!stepOk || stepSkip != null)
                yield break;
            Face(Middle());
            yield return WaitStanceQuiet();
        }
        // Read again: a step in can cross behind the pack, and turned by the side read before it the look came back toward
        // the pack's facing (b62: 96 and 69 degrees off it, 173 and 147 expected).
        side = Side();
        left = side >= 0f;
        float turn = left ? 1f : -1f;
        VRRig.Instance.RotateYaw(turn * MpPackBodyTurn);
        var hands = applyHands;
        var neck = Quaternion.Euler(0f, turn * MpPackNeckTurn, 0f);
        VRInput.TestOverride = () =>
        {
            hands();
            VRInput.HeadRotation = neck * VRInput.HeadRotation;
        };
        try
        {
            yield return Wait(0.5f);
            float off = Vector3.Angle(
                HelperFunctions.ZeroY(c.data.lookDirection),
                HelperFunctions.ZeroY(visuals.transform.forward)
            );
            // Within 110° vanilla takes the hold anyway, so a pass would not show the hand pick (SocialPatches.PackPick).
            if (off < 110f)
            {
                SetupSkip(
                    F(
                        $"the look is only {off:0}° off the pack's facing, which vanilla accepts ({Mathf.Abs(side):0}° off it facing the pack, then turned {turn * (MpPackBodyTurn + MpPackNeckTurn):+0;-0}°)"
                    )
                );
                yield break;
            }
            float past = PastArm(left, Middle());
            if (past > 0f)
            {
                SetupSkip(F($"the host's pack is {past:0.00} m past a real arm's reach"));
                yield break;
            }
            yield return MoveTo(left, Middle, 0.6f);
            // Where the grip reads the hand: on the drawn pack, and out of the old pick's sqrt(1.6) reach of the pivot,
            // or the step would pass on the pivot pick too (#411).
            var hand = (left ? VRRig.Instance.LeftHand : VRRig.Instance.RightHand).position;
            float gap = SocialHands.PackGap(visuals, hand);
            float toPivot = Vector3.Distance(hand, visuals.transform.position);
            float oldRadius = SocialConfig.Instance.Reach * Mathf.Sqrt(1.6f);
            float headOff = Vector3.Angle(
                HelperFunctions.ZeroY(Middle() - c.Head),
                HelperFunctions.ZeroY(visuals.transform.forward)
            );
            string handNote = F(
                $"the head {headOff:0}° round from behind the pack's middle (the game's limit 110°), the hand {gap:0.00} m off the drawn pack (margin {SocialHands.PackMargin:0.00}), {toPivot:0.00} m from its pivot (old radius {oldRadius:0.00}), the drawn middle {Vector3.Distance(Middle(), visuals.transform.position):0.00} m from the pivot, the eye {FlatDistance(VRRig.Instance.Head.position, Middle()):0.00} m from it level ({eyeOff:0.00} before any step back), {WornPackPick.BehindRoom(hand.N(), host.Center.N(), visuals.transform.forward.N()):0.00} m inside the cone behind the pack, A grounded {c.data.isGrounded}"
            );
            if (Inventory.BodyInventory.Instance.HandInSlot(left))
            {
                SetupSkip(
                    "the pack's middle is in A's own slot, which keeps the hand: " + handNote
                );
                yield break;
            }
            if (gap >= SocialHands.PackMargin || toPivot < oldRadius)
            {
                SetupSkip(
                    "the hand is not on the pack's middle, out of the pivot's pick: " + handNote
                );
                yield break;
            }
            // The pack's cast takes no time (its openRadialMenuTime reads 0 at runtime), so the game's hold lives one frame:
            // it starts on the press and finishes on the next (Interaction.cs:119-143). Watched from the grip on, every
            // frame, or a press early in the grip's ramp ended the hold before a poll after it (#411 rig runs, 1 in 3 at
            // 1.10).
            if (!Inventory.PackHold.PanelOn)
            {
                SetupSkip("the pack panel is off, so no panel can open on the host's pack");
                yield break;
            }
            var panel = Panels.Panel(Inventory.PackPanel.PointedPanel);
            // A step that timed out is dropped without its finally: its watch stops here, before a new one starts.
            if (packWatchRun != null)
                StopCoroutine(packWatchRun);
            packWatch = default;
            packWatchRun = StartCoroutine(WatchPackHold(c, host, panel));
            try
            {
                yield return GripTo(left, 1f, 0.1f);
                for (float end = Now + 2f; Now < end && !packWatch.Held; )
                    yield return null;
                if (!packWatch.Held)
                {
                    Fail("the pack hold did not start with " + handNote);
                    yield break;
                }
                // The finished hold opens the panel (FriendPackCast, PackPanel.OpenFor); the wheel never does.
                for (
                    float end = Now + visuals.GetInteractTime(c) + 2f;
                    Now < end && !packWatch.Opened;

                )
                    yield return null;
                Script(left).Grip = 0f;
                for (float until = Now + 0.5f; Now < until; )
                    yield return null;
            }
            finally
            {
                packWatch.Stop = true;
                StopCoroutine(packWatchRun);
                packWatchRun = null;
            }
            if (!packWatch.Opened)
                Fail("the hold on the host's pack opened no panel on it: " + PackNote());
            else if (packWatch.Wheel)
                Fail("the hold on the host's pack opened A's backpack wheel");
            else if (!SocialHands.WearsPack(host))
                Fail("the host lost its pack to the hold");
            else
                stepNote = F(
                    $"host's pack held from behind by the {(left ? "left" : "right")} hand, looking {off:0}° off its facing, held from frame {packWatch.HeldFrame}, its panel open on the host from frame {packWatch.OpenedFrame}; {handNote}"
                );
        }
        finally
        {
            VRInput.TestOverride = hands;
        }
    }

    /// <summary>The least level distance (m) from A's eye to the host's pack for dummy.pack's grip: past A's own belt slots
    /// (0.37 m round the hips and 0.13 m wide, Core BodySlotLayout), and within a real arm's reach.</summary>
    const float MpPackEyeClear = 0.65f;

    /// <summary>What <see cref="WatchPackHold"/> saw from the grip on: the game's hold on a worn pack, the pointed panel open
    /// on the host's pack, A's own wheel, and the first frame of each.</summary>
    struct PackWatch
    {
        public bool Held;
        public bool Opened;
        public bool Wheel;
        public bool Stop;
        public int HeldFrame;
        public int OpenedFrame;
    }

    PackWatch packWatch;

    Coroutine packWatchRun;

    /// <summary>dummy.pack's watch, each frame after the game's interaction (end of frame) until stopped: latches the hold
    /// (<c>currentHeldInteractible</c>), the panel state read off <paramref name="panel"/>, and A's wheel.</summary>
    IEnumerator WatchPackHold(Character c, Character host, Inventory.PackPanelState panel)
    {
        var endOfFrame = new WaitForEndOfFrame();
        while (!packWatch.Stop)
        {
            if (
                !packWatch.Held
                && Interaction.instance != null
                && Interaction.instance.currentHeldInteractible is BackpackOnBackVisuals
            )
            {
                packWatch.Held = true;
                packWatch.HeldFrame = Time.frameCount;
            }
            if (!packWatch.Opened && panel.Open && panel.Wearer == host)
            {
                packWatch.Opened = true;
                packWatch.OpenedFrame = Time.frameCount;
            }
            packWatch.Wheel |= c != null && c.data.usingBackpackWheel;
            yield return endOfFrame;
        }
    }

    /// <summary>Set by <see cref="BehindHost"/>: A stands behind the host.</summary>
    bool mpBehind;

    /// <summary>Walks to a spot behind the host: straight behind, else 45° to either side of behind (the pack still
    /// faces the hand from there). MP run 10: straight behind was blocked 1.2 m short. Sets <see cref="mpBehind"/>.</summary>
    IEnumerator BehindHost(Character host)
    {
        var c = Character.localCharacter;
        mpBehind = false;
        foreach (float yaw in new[] { 0f, 45f, -45f })
        {
            var facing = host.data.lookDirection_Flat.normalized;
            var back = Quaternion.Euler(0f, yaw, 0f) * -facing;
            Vector3 Spot() => host.Center + back * 0.8f;
            // From the host's front the straight line to their back runs into them (MP run 13: no spot behind was
            // reached): go round their nearer side first, walking round what blocks that too.
            var from = c.Center - host.Center;
            from.y = 0f;
            if (Vector3.Dot(from, facing) > -0.3f)
            {
                var side = Vector3.Cross(Vector3.up, facing);
                if (Vector3.Dot(side, from) < 0f)
                    side = -side;
                var round = host.Center + side * 1.2f;
                yield return MpWalkAround(() => round, 0.4f, MpPackWalkSeconds, 2);
            }
            yield return MpWalkAround(Spot, 0.3f, MpPackWalkSeconds, 2);
            var miss = Spot() - c.Center;
            miss.y = 0f;
            if (
                miss.magnitude <= 0.5f
                && Vector3.Dot(c.Center - host.Center, host.data.lookDirection_Flat) < 0f
            )
            {
                mpBehind = true;
                yield break;
            }
        }
    }

    /// <summary>
    /// vr.330-pack-stash (issues #46, #47, #257): A holds a small item packs take and stands behind the host. The item
    /// hand points at the host's worn pack, which opens its panel from behind; its laser on an empty pocket and a slow
    /// release put the item in through the game's own stash (CharacterBackpackHandler.StashInBackpack,
    /// CharacterBackpackHandler.cs:127-136), into the pocket the laser showed (#105). mp-check expects
    /// RPCAddItemToCharacterBackpack on B.
    /// </summary>
    IEnumerator MpPackStash()
    {
        yield return HostWearsPack();
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        var visuals =
            host != null && host.refs.backpackHandler != null
                ? host.refs.backpackHandler.activeBackpackVisuals
                : null;
        if (visuals == null || !SocialHands.WearsPack(host))
        {
            SetupSkip("the host wears no pack");
            yield break;
        }
        if (!Inventory.PackHold.PanelOn)
        {
            stepSkip = "Inventory.PackPanel is off";
            yield break;
        }
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var info = new ItemHoldInfo();
        yield return GrabReachable(
            i =>
                i.UIData.canBackpack
                && i is not Backpack
                && info.Bind(i)
                && info.Profile.Handedness == Handedness.OneHand,
            null,
            NearItems,
            5,
            nextOnMiss: true,
            spawn: MpFood
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        cpItemId = item.itemID;
        // Carried back first: held at rest ahead, the food ended the walk at the host's mouth and the mouth dwell fed
        // them (GetFedItemRPC, 1.1 s in the zone, #100).
        yield return CarryFoodBack(LocalHold.ItemInLeftHand);
        yield return BehindHost(host);
        if (!mpBehind)
        {
            SetupSkip("no reachable spot behind the host");
            yield break;
        }
        // At the pack's middle as drawn: its pivot, where the pick aimed before #411, is 0.35 m off at its lower rear edge.
        Face(SocialHands.PackMiddle(visuals));
        yield return WaitStanceQuiet();
        bool left = LocalHold.ItemInLeftHand;
        // The put destroys the held instance, and a destroyed object's name throws (MP run 14, #100).
        string itemName = item.name;
        ushort itemId = item.itemID;
        yield return PointAtPack(left, () => SocialHands.PackMiddle(visuals), visuals, 3f);
        if (!stepOk)
            yield break;
        const int pointed = Inventory.PackPanel.PointedPanel;
        var slots = BackpackReference.GetFromEquippedBackpack(host).GetData();
        int pocket = EmptyPocket(slots, Panels.Panel(pointed).Pockets);
        if (pocket < 0)
        {
            SetupSkip("the host's pack has no empty pocket");
            yield break;
        }
        yield return AimRow(left, pointed, pocket, Inventory.RowAct.Put, 2f);
        if (!stepOk)
            yield break;
        yield return ReleaseOnRow(left, pointed, pocket);
        yield return UntilPack(
            () => HeldItem() == null,
            2f,
            "the item stayed in hand over the empty pocket"
        );
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);
        int at = PocketOf(BackpackReference.GetFromEquippedBackpack(host).GetData(), itemId);
        if (Panels.LastPut != pocket || at != pocket)
            Fail(
                F(
                    $"the laser showed pocket {pocket}, the put went to {Panels.LastPut} and {itemName} is in pocket {at} of the host's pack"
                )
            );
        else
            stepNote = F(
                $"{itemName} let go over pocket {pocket} of the host's pack from behind went into it"
            );
    }

    /// <summary>
    /// vr.434-point-friend-pack (#71, #100, #144, #257): with both hands free behind the host, one hand points at the
    /// host's worn pack and its grip on a filled pocket takes that item into the hand (the game's pickup,
    /// <c>Item.Interact</c>); its laser moved to an empty pocket and a slow release put it back in. mp-check expects
    /// RPCAddItemToCharacterBackpack on B.
    /// </summary>
    IEnumerator MpPointFriendPack()
    {
        yield return HostWearsPack();
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        var visuals =
            host != null && host.refs.backpackHandler != null
                ? host.refs.backpackHandler.activeBackpackVisuals
                : null;
        if (visuals == null || !SocialHands.WearsPack(host))
        {
            SetupSkip("the host wears no pack");
            yield break;
        }
        if (!Inventory.PackHold.PanelOn)
        {
            stepSkip = "Inventory.PackPanel is off";
            yield break;
        }
        yield return FreeHands();
        if (!stepOk)
            yield break;
        const int pointed = Inventory.PackPanel.PointedPanel;
        var data = BackpackReference.GetFromEquippedBackpack(host).GetData();
        int from = -1;
        for (int i = 0; data != null && i < data.itemSlots.Length && from < 0; i++)
        {
            var s = data.itemSlots[i];
            if (s != null && !s.IsEmpty() && s.prefab.UIData.canPocket)
                from = i;
        }
        if (from < 0)
        {
            SetupSkip("nothing in the host's pack to take (vr.330 put nothing in)");
            yield break;
        }
        ushort itemId = data.itemSlots[from].prefab.itemID;
        cpItemId = itemId;
        yield return BehindHost(host);
        if (!mpBehind)
        {
            SetupSkip("no reachable spot behind the host");
            yield break;
        }
        // At the pack's middle as drawn: its pivot, where the pick aimed before #411, is 0.35 m off at its lower rear edge.
        Face(SocialHands.PackMiddle(visuals));
        yield return WaitStanceQuiet();
        bool left = !VRInput.LeftHanded;
        yield return PointAtPack(left, () => SocialHands.PackMiddle(visuals), visuals, 3f);
        if (!stepOk)
            yield break;
        yield return AimRow(left, pointed, from, Inventory.RowAct.Take, 2f);
        if (!stepOk)
            yield break;
        yield return GripTo(left, 1f, 0.1f);
        yield return UntilPack(
            () =>
                HeldItem() != null
                && HeldItem().itemID == itemId
                && LocalHold.ItemInLeftHand == left,
            4f,
            F($"the grip on pocket {from} of the host's pack did not bring its item into the hand")
        );
        if (!stepOk)
            yield break;
        string itemName = HeldItem().name;
        int to = -1;
        data = BackpackReference.GetFromEquippedBackpack(host).GetData();
        for (
            int i = 0;
            data != null
                && i < Mathf.Min(Panels.Panel(pointed).Pockets, data.itemSlots.Length)
                && to < 0;
            i++
        )
        {
            if (i != from && data.itemSlots[i] != null && data.itemSlots[i].IsEmpty())
                to = i;
        }
        if (to < 0)
        {
            SetupSkip("no other empty pocket to put it back into");
            yield break;
        }
        yield return AimRow(left, pointed, to, Inventory.RowAct.Put, 2f);
        if (!stepOk)
            yield break;
        yield return ReleaseOnRow(left, pointed, to);
        yield return UntilPack(
            () => HeldItem() == null,
            2f,
            "the item stayed in hand over the empty pocket"
        );
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);
        int at = PocketOf(BackpackReference.GetFromEquippedBackpack(host).GetData(), itemId);
        if (at != to)
            Fail(F($"{itemName} is in pocket {at} of the host's pack, the laser was on {to}"));
        else
            stepNote = F(
                $"{itemName} taken from pocket {from} of the host's pack by pointing from behind and put back into pocket {to}"
            );
    }

    /// <summary>How far (m, level) A's body may move while A takes its Jetpack off standing still: past it the take-off
    /// threw the player (#317: one run moved them 2.5 m; a calm take-off moves the body a few centimetres).</summary>
    const float MpJetpackThrown = 0.5f;

    /// <summary>
    /// vr.317b-mp-jetpack-held (#317): A wears a Jetpack (spawned as <see cref="MpWearOwnPack"/> does), takes it off its
    /// back into the hand by the grip over the shoulder (Held), holds it 1 s and B shoots A's copy holding it
    /// (<c>C38-jetpack-held</c>), then A puts it back on and drops it off its back (<see cref="MpPackOff"/>), so the
    /// later steps start with the back empty. FAIL when the take-off is not Held or A's body moves more than
    /// <see cref="MpJetpackThrown"/> during it; the note gives the most it moved.
    /// </summary>
    IEnumerator MpJetpackHeld()
    {
        var c = Character.localCharacter;
        if (!Inventory.PackHold.PanelOn || PackBodySlot() < 0)
        {
            stepSkip = "Inventory.PackPanel or Inventory.BodySlots is off";
            yield break;
        }
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return MpWearOwnPack(BackpackSlot.BackpackType.Jetpack);
        if (!stepOk || stepSkip != null)
            yield break;
        OnRestore(() => Safe("mp.pack-off", MpPackOff));
        bool left = !VRInput.LeftHanded;
        var body0 = c.Center;
        float most = 0f;
        void Moved() => most = Mathf.Max(most, LevelOf(c.Center - body0));
        yield return Sampled(ShoulderGrip(left), Moved);
        yield return Sampled(
            UntilPack(() => HeldCarry(c, left), 2f, "the Jetpack take-off is not Held"),
            Moved
        );
        if (!stepOk)
            yield break;
        yield return Sampled(Wait(1f), Moved);
        yield return PeerShot("C38-jetpack-held");
        yield return Wait(0.7f);
        string seen = F(
            $"{Side(left)} hand took the Jetpack off into the hand, the body moved {most:0.00} m"
        );
        if (most > MpJetpackThrown)
        {
            Fail(F($"the take-off threw the body (limit {MpJetpackThrown:0.0} m): {seen}"));
            yield break;
        }
        yield return SlowOpenAt(left, ShoulderWorld);
        yield return UntilPack(
            () => !Carrier.Active && BackFilled(c) && !PackInHand(c),
            2f,
            "the release behind the shoulder did not put the Jetpack on"
        );
        if (!stepOk)
            yield break;
        yield return StandUp(left);
        stepNote = seen + ", put it back on";
    }

    /// <summary>
    /// vr.673-mp-belt-order (#444): A lets a <see cref="MpPlainItem"/> go at another belt position than its own, a free
    /// one when there is one, and draws it from there. A's own hotbar must hold the same items by game slot throughout.
    /// mp-check: between <c>windowStart</c> and <c>windowEnd</c> B got an <c>EquipSlotRpc</c> -1 and one with
    /// <c>gameSlot</c> from A, and nothing else.
    /// </summary>
    IEnumerator MpBeltOrder()
    {
        var c = Character.localCharacter;
        var inv = Inventory.BodyInventory.Instance;
        if (
            !inv.Valid
            || !Inventory.InventoryConfig.Instance.HolsterOnRelease
            || !Inventory.SlotGhosts.Showing
        )
        {
            stepSkip = "body slots, HolsterOnRelease or the slot ghosts off";
            yield break;
        }
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return GrabReachable(
            i => i.name.StartsWith(MpPlainItem, StringComparison.Ordinal),
            null,
            NearItems,
            3,
            nextOnMiss: true,
            spawn: MpPlainItem
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var selected = c.refs.items.currentSelectedSlot;
        if (selected.IsNone || selected.Value >= BodySlotLayout.MaxHotbar)
        {
            SetupSkip("A's pockets are full, so the item has no belt slot");
            yield break;
        }
        byte game = selected.Value;
        var item = c.player.GetItemSlot(game).prefab;
        cpItemId = item.itemID;
        // No later step starts with this order.
        OnRestore(inv.ResetOrder);
        inv.ResetOrder();
        // In the game's order a position shows the slot of its own number.
        int to = -1;
        for (byte i = 0; i < BodySlotLayout.MaxHotbar; i++)
            if (i != game && (to < 0 || (SlotEmpty(c, i) && !SlotEmpty(c, (byte)to))))
                to = i;
        var order = new[] { 0, 1, 2 };
        order[to] = game;
        order[game] = to;
        string belt = string.Join(",", order);
        bool left = LocalHold.ItemInLeftHand;
        yield return CarryFoodBack(left);
        // Past the pickup's own RPCs.
        yield return Wait(1f);
        cpExtra["gameSlot"] = game.ToString(CultureInfo.InvariantCulture);
        Extra("belt", belt);
        cpExtra["windowStart"] = Unix.ToString("0.###", CultureInfo.InvariantCulture);
        yield return StowAtPosition(left, to, belt, "stow");
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);
        yield return DrawAtPosition(left, to, item, "draw");
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);
        cpExtra["windowEnd"] = Unix.ToString("0.###", CultureInfo.InvariantCulture);
        stepNote =
            $"{Side(left)} hand put {item.name} (game slot {game}) at position {to} and drew it from there; the belt then showed {belt}";
    }

    /// <summary>
    /// vr.321b-mp-drop-on-friend (#382): A gets a <see cref="MpPlainItem"/>, the host is stood
    /// <see cref="MpFootHostAt"/> m in front of A, and A lets it go from a squat <see cref="MpFootDropHeight"/> m over
    /// the host's planted foot nearer A. For 2 s after, the host must not be moved (at most
    /// <see cref="MpFootPush"/> on A's copy of them, which mp-check backs with B's own fall flag) and A's own ground must
    /// never read as moving (<see cref="LocomotionInput.SlideOrGround"/>, which lets go of A's view hold); the host's move
    /// is judged only for an item that landed on their foot. SKIP when the item hung off its drop point or landed more
    /// than 0.4 m from that foot.
    /// </summary>
    IEnumerator MpDropOnFriendFoot()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return GrabReachable(
            i => i.name.StartsWith(MpPlainItem, StringComparison.Ordinal),
            null,
            NearItems,
            3,
            nextOnMiss: true,
            spawn: MpPlainItem
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var held = HeldItem();
        if (held == null)
        {
            Fail("staging: nothing in hand after the fetch");
            yield break;
        }
        ushort id = held.itemID;
        // Read before the drop: the held item is destroyed and a new one spawned (CharacterItems.cs:400-415).
        string itemName = held.name;
        cpItemId = id;
        yield return WalkTo(HostCenter, MpBodiesMeet + 0.4f, true);
        if (!stepOk)
            yield break;
        var host = Host();
        if (host == null)
        {
            Fail("no host to drop it on");
            yield break;
        }
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        bool left = LocalHold.ItemInLeftHand;
        yield return CarryFoodBack(left);
        // In front of them, so the toes of the foot it lands on point at A.
        yield return MpToHostFront(host);
        if (!stepOk || stepSkip != null)
            yield break;
        yield return EyeOverBody();
        float overGround = host.Center.y - GroundY(host.Center);
        float at = MpFootHostAt;
        Vector3 FootOf(BodypartType t) => HostPart(host, t);
        var footPart = BodypartType.Foot_R;
        // Level, from A's middle to the side of the hand that holds the item.
        Vector3 Side() =>
            Vector3.Cross(Vector3.up, Flat(host.Center - c.Center)) * (left ? -1f : 1f);
        Vector3 Foot() => FootOf(footPart);
        // Before the toes and on the outer side, not over the foot: a scout's knee stands 0.25 m over the foot bone and
        // 0.1-0.3 m ahead of it, so the point over the foot is inside the leg, and their knee, hip or arm kept the Compass
        // 0.2-1.1 m off it (#382, four two-client rounds and every dummy run).
        Vector3 Out() => Flat(c.Center - Foot());
        Vector3 Drop() =>
            Foot() + Out() * MpFootToA + Side() * MpFootOut + Vector3.up * MpFootDropHeight;
        var grip = HeldGrip.Of(rig, Script(left), held);
        // Where the item hung and what stood round it, for a skip to name.
        string DropStand()
        {
            if (held == null)
                return "the item is gone";
            var driver = AvatarPoseDriver.Of(c);
            var from = held.Center() - Foot();
            var toA = Out();
            string Leg(BodypartType footOf, BodypartType kneeOf) =>
                F(
                    $"foot {FootOf(footOf).y - GroundY(FootOf(footOf)):0.00} m up, knee {Vector3.Dot(FootOf(kneeOf) - Foot(), toA):+0.00;-0.00} m toward A and {FootOf(kneeOf).y - Foot().y:0.00} m over the foot"
                );
            return F(
                $"it hung {Vector3.Dot(from, toA):+0.00;-0.00} m toward A, {Vector3.Dot(from, Vector3.Cross(Vector3.up, toA)):+0.00;-0.00} m across and {from.y:+0.00;-0.00} m over the foot, {(driver != null && driver.HeldBackBody == host ? "kept by the host's body" : "not kept by the host")}, {(driver != null ? driver.HeldItemGap : -1f):0.00} m from its place, the drawn hand {(driver != null && driver.ReachGap(left, out float handShort) ? handShort : -1f):0.00} m short; A's eye {headDrop:0.00} m stooped and {Vector3.Distance(rig.Head.position, rig.Hand(left).position):0.00} m from the hand, the middles {FlatDistance(c.Center, host.Center):0.00} m apart, A {Social.SocialHands.OffFront(host, rig.Head.position):0} deg off their front; their left {Leg(BodypartType.Foot_L, BodypartType.Knee_L)}; their right {Leg(BodypartType.Foot_R, BodypartType.Knee_R)}"
            );
        }
        float logged = 0f;
        void Trace()
        {
            if (Now < logged)
                return;
            logged = Now + 0.1f;
            Plugin.Log.LogInfo("[mptest] foot-drop trace: " + DropStand());
        }
        // Their knee still catches it at times, and they hop: up again and once more, as a player would.
        for (int go = 1; ; go++)
        {
            // The host stood off A, then once more by what their foot is off the wanted distance: closer than the bodies meet
            // (0.75 m, as before) they pushed each other 0.84-1.26 m apart and the item had to come down between two bodies
            // that touched (#382, four rounds and every dummy run).
            for (int tries = 0; tries < 3; tries++)
            {
                var spot = c.Center + Flat(host.Center - c.Center) * at;
                float ground = GroundY(spot);
                if (float.IsNaN(ground) || float.IsNaN(overGround))
                {
                    SetupSkip("no ground under the spot in front of A for the host");
                    yield break;
                }
                spot.y = ground + overGround;
                yield return HostTo(spot, optional: false);
                if (AskFailed)
                    yield break;
                float still = 0f;
                yield return WaitFor(
                    () =>
                    {
                        still =
                            !host.warping && host.data.avarageVelocity.magnitude < 0.2f
                                ? still + Time.unscaledDeltaTime
                                : 0f;
                        return still >= 0.5f;
                    },
                    4f
                );
                // The planted foot on the side of A's holding hand, so the item comes down past neither leg: the dummy can stand
                // with a leg raised forward, that foot up to 1 m off the ground.
                float lowest = Mathf.Min(
                    FootOf(BodypartType.Foot_L).y,
                    FootOf(BodypartType.Foot_R).y
                );
                float most = float.MinValue;
                foreach (var t in new[] { BodypartType.Foot_L, BodypartType.Foot_R })
                {
                    var f = FootOf(t);
                    float d = Vector3.Dot(f - host.Center, Side());
                    if (f.y <= lowest + 0.15f && d > most)
                    {
                        most = d;
                        footPart = t;
                    }
                }
                float nearest = FlatDistance(c.Center, FootOf(footPart));
                Plugin.Log.LogInfo(
                    F(
                        $"[mptest] foot-drop stand {tries + 1}: the host put {at:0.00} m off, now {FlatDistance(c.Center, host.Center):0.00} m, their planted foot {nearest:0.00} m from A's middle"
                    )
                );
                // A miss under 0.3 m stays: a squat still reaches, and the game's warp moves nothing within 0.2 m of its target
                // (Character.cs:1954). The host never nearer than 1.05 m: put 0.88 m off to bring a far foot in, the dummy hopped
                // against A and lifted the foot 0.6 m.
                float apart = FlatDistance(c.Center, host.Center);
                if (Mathf.Abs(nearest - MpFootAway) <= 0.3f && apart >= MpFootApart)
                    break;
                // Slid down the slope onto A (put 1.15 m off, 0.94 m apart when still), they hop as well: put as much farther off.
                at = Mathf.Clamp(
                    apart < MpFootApart ? at + MpFootHostAt - apart : at + MpFootAway - nearest,
                    1.05f,
                    1.5f
                );
            }
            Face(Foot());
            yield return HoldingHandSettled();
            grip = HeldGrip.Of(rig, Script(left), held);
            // Down outside their outline first, then in to the drop point.
            yield return Sampled(
                ReachDown(
                    left,
                    () =>
                        CapToReach(
                            Drop()
                                + (Out() + Side()) * MpFootClear
                                + Vector3.up * MpFootClear
                                - grip.World(rig, Script(left))
                        ),
                    0.6f
                ),
                Trace
            );
            yield return Sampled(
                ReachDown(left, () => CapToReach(Drop() - grip.World(rig, Script(left))), 0.6f),
                Trace
            );
            yield return Sampled(Wait(0.4f), Trace);
            // The item turns in the hand as the arm goes down, so its offset from the controller is read again there: from the
            // carry's offset it hung free and still 0.15-0.22 m to the side of its drop point (rig runs at both scales).
            if (held != null)
                grip = HeldGrip.Of(rig, Script(left), held);
            yield return Sampled(
                ReachDown(left, () => CapToReach(Drop() - grip.World(rig, Script(left))), 0.4f),
                Trace
            );
            yield return Sampled(Wait(0.3f), Trace);
            float off =
                held != null ? Vector3.Distance(held.Center(), Drop()) : float.PositiveInfinity;
            if (off <= MpFootAim)
                break;
            string missed = F(
                $"the item hung {off:0.00} m from its drop point {MpFootDropHeight:0.00} m over the host's foot (limit {MpFootAim:0.00}), A's middle {FlatDistance(c.Center, Foot()):0.00} m from the foot; {DropStand()}"
            );
            Plugin.Log.LogInfo(F($"[mptest] foot-drop go {go}: ") + missed);
            yield return StandUp(left);
            if (go == MpFootGoes || held == null || HeldItem() != held)
            {
                SetupSkip(missed);
                yield break;
            }
            yield return CarryFoodBack(left);
        }
        var foot = Foot();
        var over = held != null ? held.Center() : foot;
        float aimed = held != null ? LevelOf(held.Center() - foot) : float.PositiveInfinity;
        var host0 = host.Center;
        float pushed = 0f;
        int let = 0;
        Item dropped = null;
        float touch = float.MaxValue;
        var shoe =
            host.refs.ragdoll != null
            && host.refs.ragdoll.partDict.TryGetValue(footPart, out var part)
                ? part.GetComponentInChildren<Collider>()
                : null;
        SnapshotItems();
        void Look()
        {
            // How near the item came to the foot's own collider: a slope can roll it off again after it hit.
            if (dropped == null && HeldItem() == null)
                dropped = NewItem(id);
            if (dropped != null && shoe != null)
                touch = Mathf.Min(
                    touch,
                    PeakXR.Interact.ItemGrabShape.Distance(
                        dropped,
                        shoe.ClosestPoint(dropped.Center()),
                        out _
                    )
                );
            if (host != null)
                pushed = Mathf.Max(pushed, LevelOf(host.Center - host0));
            if (LocomotionInput.SlideOrGround)
                let++;
        }
        yield return Sampled(DropHeld(), Look);
        yield return Sampled(StandUp(left), Look);
        if (!stepOk)
            yield break;
        yield return Sampled(Wait(1.5f), Look);
        float gap = dropped != null ? LevelOf(dropped.Center() - foot) : float.PositiveInfinity;
        if (dropped != null)
            Extra("landing", dropped.Center());
        string seen = F(
            $"{itemName} let go {aimed:0.00} m (level) from the host's {(footPart == BodypartType.Foot_L ? "left" : "right")} foot, {over.y - foot.y:0.00} m over it, came within {GapNote(touch)} of it and landed {gap:0.00} m from it; the host moved {pushed:0.00} m in the 2 s after, A's ground read as moving on {let} frames"
        );
        if (let > 0)
            Fail("A's ground read as moving after the drop on the host's foot: " + seen);
        // The host's move is judged only for an item that came down on their foot: one that landed elsewhere did not
        // push them.
        else if (touch > MpFootTouch)
            SetupSkip("the item never touched the host's foot: " + seen);
        else if (pushed > MpFootPush)
            Fail(F($"the item on their foot moved the host (limit {MpFootPush:0.00} m): {seen}"));
        else
            stepNote = seen;
    }

    /// <summary>How far (m, level) the host may move while an item lands on their foot: their copy's own sway.</summary>
    const float MpFootPush = 0.15f;

    /// <summary>How far (m, level) in front of A's middle the host is first stood for the drop: clear of A's body, with room
    /// for the item to come down between the two.</summary>
    const float MpFootHostAt = 1.15f;

    /// <summary>How far (m, level) from A's middle the foot under the drop should be: a squat reaches the drop point with the
    /// eye about 0.3 m ahead of the middle, and the bodies stay apart.</summary>
    const float MpFootAway = 1f;

    /// <summary>The least (m, level) between the two middles for the drop: nearer, the dummy hops against A.</summary>
    const float MpFootApart = 1f;

    /// <summary>How many times A stands the host and reaches for their foot before the step skips.</summary>
    const int MpFootGoes = 3;

    /// <summary>How high (m) over the foot the item is let go: low enough to land on it.</summary>
    const float MpFootDropHeight = 0.3f;

    /// <summary>How near (m) the item must hang to its drop point to be let go there.</summary>
    const float MpFootAim = 0.15f;

    /// <summary>How far (m, level) from the foot bone the drop point lies, toward A and to the outer side: over the toes'
    /// edge, clear of the knee.</summary>
    const float MpFootToA = 0.3f,
        MpFootOut = 0.15f;

    /// <summary>How near (m) the item must have come to the foot's collider to count as having hit it.</summary>
    const float MpFootTouch = 0.03f;

    /// <summary>How far (m) out toward A and up from the drop point the item comes down first, clear of the friend's body.</summary>
    const float MpFootClear = 0.25f;

    /// <summary>A pack on A's own back for the carry steps: asked of B (or spawned by A under a-host) beside A and
    /// put on by the game's pickup (<c>Backpack.Wear</c>, Backpack.cs:51-54).</summary>
    IEnumerator MpWearOwnPack(BackpackSlot.BackpackType type = BackpackSlot.BackpackType.Backpack)
    {
        var c = Character.localCharacter;
        if (BackFilled(c))
            yield break;
        var prefab = PackPrefab(type);
        if (prefab == null)
        {
            Fail($"setup failed: no {type} item");
            yield break;
        }
        string prefabName = prefab.gameObject.name;
        if (MpAHosts)
            askResult = MpSpawnItem(prefabName, SpawnSide(c), out askNote)
                ? AskResult.Ok
                : AskResult.Refused;
        else
            yield return Ask(MpRequest.SpawnItem, 5f, SpawnSide(c), prefabName, optional: true);
        if (AskFailed)
        {
            SetupSkip("no pack for A to carry: " + askNote);
            yield break;
        }
        Backpack pack = null;
        for (float until = Now + 3f; pack == null && Now < until; )
        {
            pack = GroundPackNear(c.Center, 3f);
            yield return null;
        }
        if (pack == null)
        {
            SetupSkip("the spawned pack did not show within 3 m");
            yield break;
        }
        pack.Wear(c);
        yield return WaitFor(() => BackFilled(c), 3f);
        if (!BackFilled(c))
            Fail("setup failed: A could not put on the spawned pack");
        yield return Wait(0.5f);
    }

    /// <summary>
    /// vr.592-mp-pack-carry (#257, Held): A's grip over the shoulder takes its pack into the hand (the game's held
    /// pack, <c>EquipSlot(3)</c>), A walks 1 m sideways, opens the hand in front (the game's drop,
    /// <c>DropItemRpc</c> slot 3), grips the pack on the ground (<c>RequestPickup</c>, then <c>EquipSlot(3)</c> into
    /// the hand) and opens behind the shoulder (<c>EquipSlot(None)</c>). mp-check: B saw those RPCs in that order.
    /// </summary>
    IEnumerator MpPackCarry()
    {
        var c = Character.localCharacter;
        if (!Inventory.PackHold.PanelOn || PackBodySlot() < 0)
        {
            stepSkip = "Inventory.PackPanel or Inventory.BodySlots is off";
            yield break;
        }
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return MpWearOwnPack();
        if (!stepOk || stepSkip != null)
            yield break;
        // Under a-host the ground grip's RequestPickup goes to A, the master: mp-check does not wait for it on B.
        Extra("aHosts", MpAHosts);
        bool left = !VRInput.LeftHanded;
        yield return ShoulderGrip(left);
        yield return UntilPack(() => HeldCarry(c, left), 2f, "the take-off is not Held");
        if (!stepOk)
            yield break;
        var side = Vector3.Cross(Vector3.up, Flat(VRRig.Instance.Head.forward));
        var goal = c.Center + side * 1f;
        yield return MpWalkBounded(() => goal, 0.3f, 6f);
        if (!HeldCarry(c, left))
        {
            Fail("the Held carry ended on the walk: " + PackNote());
            yield break;
        }
        yield return SlowOpenAt(left, () => ChestFront());
        yield return UntilPack(
            () => !BackFilled(c),
            2f,
            "the Held pack opened in front did not drop"
        );
        if (!stepOk)
            yield break;
        yield return Wait(1f);
        var dropped = GroundPackNear(VRRig.Instance.Hand(left).position, 1.5f);
        if (dropped == null)
        {
            Fail("no pack on the ground within 1.5 m of the hand after the drop");
            yield break;
        }
        // The name B logs the pickup on (a networked copy's name is the same on every client).
        Extra("packItem", dropped.gameObject.name);
        yield return GroundGrip(left, dropped);
        yield return UntilPack(
            () => HeldCarry(c, left),
            3f,
            "the ground grip did not take the pack into the hand"
        );
        if (!stepOk)
            yield break;
        yield return SlowOpenAt(left, ShoulderWorld);
        yield return UntilPack(
            () => !Carrier.Active && BackFilled(c) && !PackInHand(c),
            2f,
            "the release behind the shoulder did not put the pack on"
        );
        if (!stepOk)
            yield break;
        yield return StandUp(left);
        yield return Wait(1f);
        stepNote =
            $"{Side(left)} hand: took the pack off (Held), carried it 1 m sideways, dropped it in front, picked it up and put it on behind the shoulder";
    }

    /// <summary>
    /// vr.593-mp-pack-two-held (#257, Worn): an item in one hand, the other's grip over the shoulder carries A's pack
    /// Worn (nothing sent: the pack stays on A's back for B). The item put into an empty pocket of the carried panel
    /// is the game's <c>StashInBackpack</c> (<c>RPCAddItemToCharacterBackpack</c>, then its <c>EquipSlot(None)</c>,
    /// CharacterBackpackHandler.cs:133); with the item hand empty the carry goes Held (<c>EquipSlot(3)</c>) within
    /// 2.5 s. The checkpoint carries <c>windowStart</c> (A's clock, after the setup's equips) and the pose byte's
    /// <c>packHandWorn</c> and <c>packHandHeld</c>, and the Worn window <c>wornFrom</c>-<c>wornTo</c> in which a modded
    /// B's samples must carry the decoded pack hand (its checkpoint, once Held, 0). B's peer shots 1 s after the
    /// take-off and 0.5 s after the switch show the pack at A's hand, then in it as a held item (modded B).
    /// </summary>
    IEnumerator MpPackTwoHeld()
    {
        var c = Character.localCharacter;
        if (!Inventory.PackHold.PanelOn || PackBodySlot() < 0)
        {
            stepSkip = "Inventory.PackPanel or Inventory.BodySlots is off";
            yield break;
        }
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return MpWearOwnPack();
        if (!stepOk || stepSkip != null)
            yield break;
        var info = new ItemHoldInfo();
        yield return GrabReachable(
            i =>
                i.UIData.canBackpack
                && i is not Backpack
                && info.Bind(i)
                && info.Profile.Handedness == Handedness.OneHand,
            null,
            NearItems,
            5,
            nextOnMiss: true,
            spawn: MpFood
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        ushort itemId = item.itemID;
        string itemName = item.name;
        cpItemId = itemId;
        bool hold = LocalHold.ItemInLeftHand;
        bool carry = !hold;
        yield return CarryFoodBack(hold);
        yield return Wait(0.5f);
        cpExtra["windowStart"] = Unix.ToString("0.###", CultureInfo.InvariantCulture);
        yield return ShoulderGrip(carry);
        yield return UntilPack(
            () => WornCarry(c, carry) && HeldItem() != null && HeldItem().itemID == itemId,
            2f,
            "the take-off beside the item is not Worn"
        );
        if (!stepOk)
            yield break;
        // The carrying hand in front, where a player holds the pack while the other points at its panel.
        yield return MoveTo(carry, () => HandFront(carry), 0.5f);
        byte wornHand = LocalHold.PackHand;
        // The Worn window on A's clock, at least 1 s: a modded B's 0.5 s samples in it carry the pack hand it decoded.
        cpExtra["wornFrom"] = Unix.ToString("0.###", CultureInfo.InvariantCulture);
        yield return Wait(1f);
        yield return PeerShot("vr593-worn");
        const int carried = Inventory.PackPanel.CarriedPanel;
        int row = EmptyPocket(WornData(c), Panels.Panel(carried).Pockets);
        if (row < 0)
        {
            SetupSkip("A's pack has no empty pocket");
            yield break;
        }
        yield return AimRow(hold, carried, row, Inventory.RowAct.Put, 2f);
        if (!stepOk)
            yield break;
        cpExtra["wornTo"] = Unix.ToString("0.###", CultureInfo.InvariantCulture);
        yield return ReleaseOnRow(hold, carried, row);
        yield return UntilPack(
            () => PocketOf(WornData(c), itemId) == row,
            2f,
            F($"{itemName} did not go into pocket {row}")
        );
        if (!stepOk)
            yield break;
        // The pack stays Worn while the laser is on its panel: the hand stands back first.
        yield return LaserOffCarried(hold);
        if (!stepOk)
            yield break;
        // B measures the switch to Held from here, as A does, not from the put.
        cpExtra["laserOff"] = Unix.ToString("0.###", CultureInfo.InvariantCulture);
        yield return UntilPack(
            () => HeldCarry(c, carry),
            2.5f,
            "the carry did not go Held within 2.5 s of the laser leaving the panel after the put"
        );
        if (!stepOk)
            yield break;
        byte heldHand = LocalHold.PackHand;
        yield return Wait(0.5f);
        yield return PeerShot("vr593-held");
        cpExtra["packHandWorn"] = wornHand.ToString(CultureInfo.InvariantCulture);
        cpExtra["packHandHeld"] = heldHand.ToString(CultureInfo.InvariantCulture);
        if (wornHand != (carry ? 1 : 2) || heldHand != 0)
        {
            Fail(
                F(
                    $"the pose byte read {wornHand} in Worn (want {(carry ? 1 : 2)}) and {heldHand} in Held (want 0)"
                )
            );
            yield break;
        }
        yield return Wait(2f);
        stepNote = F(
            $"{Side(carry)} hand carried the pack Worn beside {itemName}, which went into pocket {row}; Held again after the put"
        );
    }

    /// <summary>After vr.593: A's pack comes off, as the game drops one (<c>DropItemFromSlotRPC(3)</c>), so the later
    /// steps start with A's back empty.</summary>
    static void MpPackOff()
    {
        var c = Character.localCharacter;
        if (c == null || c.player == null || !BackFilled(c))
            return;
        if (PackInHand(c))
            c.refs.items.EquipSlot(Optionable<byte>.None);
        Carrier.End();
        Inventory.PackHold.DropFromSlot(
            c,
            c.Center + c.data.lookDirection_Flat * 0.6f + Vector3.up * 0.25f
        );
    }

    /// <summary>Body and neck turn (degrees) of the pack step: 120° in all, past vanilla's 110° (BackpackOnBackVisuals.cs:102).</summary>
    const float MpPackBodyTurn = 45f;

    const float MpPackNeckTurn = 75f;

    /// <summary>
    /// pal-jump (CharacterMovement.StandOnPlayer :992-1022, CheckForPalJump :1024-1034): A crouches by a scripted head
    /// dip (player.locomotion's physical crouch), the host is put on A's head (<see cref="HostOntoA"/>, the game's warp
    /// RPC), and A jumps with the jump button. B's own client boosts B (JumpRpc true, checked by
    /// tools/mp-check.sh). Up to three jumps, as two players try it: the boost needs B's own client to have felt A under it
    /// within 0.3 s of the jump (CharacterMovement.cs:1021), and B sways on the head and loses touch now and then (b66:
    /// 0.33 s; 14 of the 15 boosted jumps before it read 0.02 to 0.08), which A's copy of B never shows. A feels no
    /// pressure ramp with a friend on its back: pal pressure is removed (only the boosted player gets a thump).
    /// </summary>
    IEnumerator PalJump()
    {
        var c = Character.localCharacter;
        yield return ToHost(1.5f);
        if (!stepOk || stepSkip != null)
            yield break;
        // The crouch is A's own gesture: with it off, nothing here can crouch, and nothing has been lowered yet.
        if (!BodyGestures.CrouchOn || VRRig.Instance.SeatedMode)
        {
            stepSkip = "Locomotion.PhysicalCrouch off or seated mode";
            yield break;
        }
        var hands = applyHands;
        float low = VRInput.HeadPosition.y * 0.6f;
        float drop = VRInput.HeadPosition.y - low;
        bool dipped = true;
        VRInput.TestOverride = () =>
        {
            hands();
            if (!dipped)
                return;
            var p = VRInput.HeadPosition;
            p.y = low;
            VRInput.HeadPosition = p;
            // The hands crouch with the head, as a player's do. Left at standing height they sat level with the
            // crouched head and 0.4 m ahead, so a modded peer drew A's arms up there (net.pose), B landed on them and
            // slid off before A jumped: no boost on modded B in MP runs 20, 21 and 23, while vanilla B (A's arms on
            // the game's crouch animation) was boosted.
            VRInput.Left.Position.y -= drop;
            VRInput.Right.Position.y -= drop;
        };
        try
        {
            var host = Host();
            bool boosted = false;
            string missed = "";
            for (int jump = 0; jump < 3; jump++)
            {
                yield return WaitFor(() => c.data.isCrouching, 2f);
                if (!c.data.isCrouching)
                {
                    Fail("setup failed: A did not crouch");
                    yield break;
                }
                // B lands on A's head and slides off within about a second (MP runs 19 and 21: B 0.65 m off A at the
                // checkpoint, so the jump 1.4 s after the warp boosted nobody). The jump goes the moment B is seen standing
                // on A, and the warp is asked again if B slid off first.
                bool onTop = false;
                float mark = CueMark();
                for (int ask = 0; ask < 2 && !onTop; ask++)
                {
                    yield return HostOntoA();
                    if (AskFailed)
                        yield break;
                    float until = Now + 3f;
                    // The host's height a moment ago: its remote position steps at the network rate, so a per-frame
                    // speed reads 0 between packets while it still falls (MP run 32: the jump went 0.9 s after the warp,
                    // before B had settled on A, and boosted nobody).
                    float sampledY = host.Center.y;
                    float sampledAt = Now;
                    float onHeadFor = 0f;
                    while (Now < until && !onTop)
                    {
                        yield return null;
                        var flat = host.Center - c.Center;
                        flat.y = 0f;
                        bool still = true;
                        if (Now - sampledAt >= 0.2f)
                        {
                            still = Mathf.Abs(host.Center.y - sampledY) < 0.05f;
                            sampledY = host.Center.y;
                            sampledAt = Now;
                        }
                        // On A's head and settled there (the warp drops B from 0.6 m above): B's own check needs B already
                        // standing on the crouched A when A's jump arrives, as JumpRpc ends A's crouch
                        // (CharacterMovement.cs:646, :1006-1013, :1021). B's centre at least 0.45 m over A's crouched head:
                        // a B standing on the ground beside A has its centre about 0.1 m over it (MP run 16, #108: B slid
                        // off, stood 0.56 m from A, counted as on top, and the jump 2.36 s after the warp boosted nobody).
                        // Standing on the head puts it about 0.85 m over; the stillness check keeps out a B still falling.
                        bool there =
                            flat.magnitude < 0.45f
                            && host.Center.y > c.Head.y + 0.45f
                            && host.Center.y < c.Head.y + 1.2f;
                        onHeadFor = there && still ? onHeadFor + Time.unscaledDeltaTime : 0f;
                        onTop = onHeadFor >= 0.3f;
                    }
                }
                if (!onTop)
                {
                    // It slid off twice: a miss like a jump that boosted nobody, and the next round asks again (b66).
                    missed +=
                        $"; jump {jump + 1}: the host never came to stand on A after two warps";
                    continue;
                }
                bool felt =
                    !Unfelt(true, CueFeel.Progress, mark) || !Unfelt(false, CueFeel.Progress, mark);
                if (felt)
                {
                    Fail(
                        "A felt a pressure ramp with the host on its back (pal pressure is removed)"
                    );
                    yield break;
                }
                // Read before the press: the head rises with the jump, and read after it the note understated the height. The
                // boost needs B on a crouched A within 0.3 s of the jump arriving (CharacterMovement.cs:1021); this is A's copy
                // of that clock, and the observer logs B's own on the JumpRpc line (#108).
                float over = host.Center.y - c.Head.y;
                float off = FlatDistance(host.Center, c.Center);
                string stood =
                    host.data.lastStoodOnPlayer == c
                        ? F($"last on A {host.data.sinceStandOnPlayer:0.00} s before")
                        : "not on A";
                // Jump is the dominant hand's primary (Bindings: VRAction.Jump); Script takes "left" (MP run 7 pressed the
                // off hand's, so A never jumped and B was never boosted).
                bool jumper = VRInput.LeftHanded;
                Script(jumper).Primary = true;
                yield return Wait(0.15f);
                Script(jumper).Primary = false;
                yield return Until(() => c.data.sinceJump < 1f, 1f, "A did not jump");
                if (!stepOk)
                    yield break;
                // B's boost is the step: B's own JumpRpc(true) reaches A too and stamps sincePalJump on A's copy of B
                // (CharacterMovement.cs:625-629, Character.cs:1281).
                yield return WaitFor(() => host.data.sincePalJump < 1f, 1.5f);
                boosted = host.data.sincePalJump < 1f;
                if (boosted)
                    break;
                missed += F(
                    $"; jump {jump + 1}: B {over:0.00} m over A's head and {off:0.00} m off it at the press, {stood}"
                );
                // Up, and down again for the next one: the jump ended the crouch.
                dipped = false;
                yield return Wait(1f);
                dipped = true;
                yield return Wait(0.3f);
            }
            if (!boosted)
            {
                Fail("the host was not boosted" + missed);
                yield break;
            }
            yield return PeerShot("boost");
            stepNote =
                "crouched under the host and jumped, the host was boosted; no pressure ramp on A"
                + missed;
        }
        finally
        {
            VRInput.TestOverride = hands;
        }
    }

    /// <summary>
    /// campfire-far (Campfire.cs:327-338, EveryoneInRange :387-398): A grips the nearest unlit campfire while the
    /// host stays outside its <c>moraleBoostRadius</c>: the FriendsFar buzz (no ring; the game's prompt names who is
    /// away), the fire stays unlit and B sees no Light_Rpc. A fire past <see cref="NearItems"/> m is reached by a warp
    /// (<see cref="MpWarp"/>), never a walk: from the beach the only unlit one is the camp at the segment's end, some
    /// 475 m off and 280 m up, so the step skipped in every run (#333; the fire at the plane wreck is always lit,
    /// <c>forceLit</c>). A warps home before the checkpoint, which compares where B sees it. SKIP by name when the level
    /// has no such fire, no ground lies beside it or the warp is refused.
    /// </summary>
    IEnumerator CampfireFar()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var host = Host();
        if (host == null)
        {
            SetupSkip("no host");
            yield break;
        }
        var fire = Nearest<Campfire>(
            c.Center,
            f =>
                !f.Lit
                && f.state == Campfire.FireState.Off
                && Vector3.Distance(host.Center, f.transform.position) > f.moraleBoostRadius
        );
        if (fire == null)
        {
            SetupSkip("no unlit campfire in the level with the host away from it");
            yield break;
        }
        var at = fire.transform.position;
        float off = Vector3.Distance(at, c.Center);
        if (off > NearItems)
        {
            // Beside the fire on the side A came from, just outside the walk's stop.
            var beside = at + Flat(c.Center - at) * 2f;
            if (!Terrain(beside + Vector3.up * 3f, Vector3.down, 8f, out var ground))
            {
                SetupSkip(F($"no ground beside {fire.name} {off:0} m off at {at:F1}"));
                yield break;
            }
            warpHome = c.Center;
            yield return MpWarp(
                c,
                CentreOver(c, ground.point + Vector3.up * 0.1f),
                F($"{fire.name} {off:0} m off")
            );
        }
        if (stepOk && stepSkip == null)
            yield return GripFarFire(host, fire, off);
        yield return WarpHome();
    }

    IEnumerator GripFarFire(Character host, Campfire fire, float off)
    {
        yield return WalkTo(() => fire.transform.position, 1.2f, true);
        if (!stepOk)
            yield break;
        float away = Vector3.Distance(host.Center, fire.transform.position);
        if (away <= fire.moraleBoostRadius)
        {
            SetupSkip(F($"the host is {away:0.0} m from {fire.name}, inside its radius"));
            yield break;
        }
        Face(fire.Center());
        bool left = VRInput.LeftHanded; // the dominant hand
        // Stooped onto the near side, as vr.80: the pile's centre is past a standing player's reach.
        yield return GripLogs(left, fire);
        if (!stepOk)
        {
            headDrop = 0f;
            yield break;
        }
        LookAtHand(left);
        float mark = CueMark();
        yield return GripTo(left, 1f, 0.1f);
        yield return ExpectBuzz(left, DenyReason.FriendsFar, mark, 2f);
        var cue = cueNote;
        Script(left).Grip = 0f;
        headDrop = 0f;
        if (!stepOk)
            yield break;
        if (fire.state != Campfire.FireState.Off)
            Fail($"{fire.name} lit with the host away");
        else
            stepNote = F(
                $"{fire.name} {off:0} m from where A began{(off > NearItems ? " (reached by a warp)" : "")}, host {away:0} m from it (radius {fire.moraleBoostRadius:0}), refused: {cue}"
            );
    }

    /// <summary>
    /// spectate (MainCameraMovement.cs:77-84): A passes out with the game's own command on its own character
    /// (Character.PassOut, :986). A passed-out player still counts as spectatable (CharacterData.canBeSpectated,
    /// :323-331), so the game watches A's own body (GetSpecPlayer, :257-260; MP run 7 waited for the host in vain),
    /// and HandleSpecSelection returns before it reads the switch presses (:189): a flick of the stick
    /// (SpectateNext) keeps the view on A and must say so (CantSwitch, player.locomotion's DenyLoneSpectate, at the
    /// hand the action's label names). A stays down until after the checkpoint, so B sees it passed out.
    /// </summary>
    IEnumerator MpSpectate()
    {
        var c = Character.localCharacter;
        if (Host() == null)
        {
            SetupSkip("no host");
            yield break;
        }
        yield return FreeHands();
        if (!stepOk)
            yield break;
        Character.PassOut();
        // PassOut's hunger is what keeps a player down: with the statuses under 1 the game wakes them after 3 s
        // (Character.HandlePassedOut, Character.cs:577), and a lit campfire's no-hunger effect refuses it
        // (CharacterAfflictions.cs:753; b62, r2: A was up again before B looked).
        if (c.refs.afflictions.statusSum < 1f)
            c.refs.afflictions.SetStatus(CharacterAfflictions.STATUSTYPE.Hunger, 1f);
        yield return Until(() => c.data.fullyPassedOut, 8f, "A never fully passed out");
        if (!stepOk)
            yield break;
        yield return Until(
            () => MainCameraMovement.specCharacter == c,
            5f,
            "the view never settled on A's own body"
        );
        if (!stepOk)
            yield break;
        // SpectateNext is the dominant stick up (Bindings); Script takes "left".
        bool stick = VRInput.LeftHanded;
        bool cueLeft = VRInput.LeftHanded;
        if (
            ControllerLabels.ForAction(
                VRAction.SpectateNext,
                VRInput.LeftHanded,
                LocalHold.ItemInLeftHand,
                out var actionLeft,
                out _
            )
        )
            cueLeft = actionLeft;
        float mark = CueMark();
        Script(stick).Stick = Vector2.up;
        yield return Wait(0.2f);
        Script(stick).Stick = Vector2.zero;
        yield return Wait(0.5f);
        if (MainCameraMovement.specCharacter != c)
        {
            Fail("the flick moved the view off A's own body");
            yield break;
        }
        yield return ExpectCue(cueLeft, DenyReason.CantSwitch, mark, false, 0.5f, seen: false);
        if (stepOk)
            stepNote = "spectating A's own body; flick refused: " + cueNote;
    }
}
