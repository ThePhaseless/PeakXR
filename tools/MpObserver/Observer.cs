using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ExitGames.Client.Photon;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Sandbox;
using Photon.Pun;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zorro.Core;

namespace MpObserver;

/// <summary>
/// The observer's script: host from the title and publish the lobby id (or, under <c>-mprole a-host</c>, join the
/// lobby A published, see <see cref="JoinLobby"/>), then log every remote character twice a second and answer each checkpoint the VR side writes with a snapshot and a screenshot. Files (all in the shared
/// directory): <c>lobby.json</c>, <c>b-observer.jsonl</c>, <c>b-summary.json</c>, JPEG shots of A
/// (<c>b-NNN-&lt;step&gt;-&lt;tag&gt;-peer.jpg</c>, <c>-peer-side</c>, <c>-peer-front</c>) and their manifest
/// <c>b-shots.jsonl</c>.
/// It reads <c>a-checkpoints.jsonl</c>, <c>a-requests.jsonl</c> and <c>a-done.json</c> from the VR side and answers
/// requests in <c>b-acks.jsonl</c>.
/// Under <c>-mprole c</c> (<see cref="Third"/>) it is C, the vanilla third client of the three-client run: it joins
/// whichever side hosts through <see cref="JoinLobby"/>, logs to <c>c-observer.jsonl</c> and <c>c-summary.json</c>,
/// takes no shots, answers no checkpoint or request, and ends on <c>a-done.json</c>.
/// </summary>
internal sealed partial class Observer : MonoBehaviour
{
    const float SampleInterval = 0.5f;
    const float LeanInterval = 0.1f;
    const float PollInterval = 0.25f;
    const float JoinWaitMinutes = 10f;
    const int MaxLogLines = 300;
    const int MaxRpcsPerCheckpoint = 60;

    internal string Dir;

    /// <summary><c>-mprole a-host</c> (<see cref="MpRole"/>): A hosts and B joins; false keeps B hosting.</summary>
    internal bool AHosts;

    /// <summary><c>-mprole c</c>: C, the third observer. It only joins and watches, and never touches B's files.</summary>
    internal bool Third;

    /// <summary><see cref="StartFlag"/> on a hosting observer: it starts the island itself.</summary>
    internal bool StartsIsland;

    string Prefix => Third ? "c-" : "b-";

    /// <summary>When B started (Unix seconds): under <see cref="AHosts"/> B takes only a <c>lobby.json</c> written
    /// after it.</summary>
    double startTime;

    readonly Dictionary<byte, int> eventCounts = new();
    readonly Dictionary<string, int> rpcCounts = new(StringComparer.Ordinal);
    readonly List<string> rpcsSince = new();
    readonly List<string> firstExceptions = new();
    readonly HashSet<int> seenActors = new();

    string outPath;
    double lobbyTime = double.MaxValue;
    readonly LogCursor checkpointLines = new();
    readonly LogCursor requestLines = new();
    int checkpoints;

    /// <summary>When the last of A's checkpoints came in (our clock), -1 before any: B stays while they keep coming
    /// (<see cref="MpRunLimit"/>).</summary>
    float lastCheckpointAt = -1f;
    int samples;
    int exceptions;
    int joinRaces;

    /// <summary>CharacterData.isInvincible (CharacterData.cs:51, internal).</summary>
    static readonly System.Reflection.FieldInfo InvincibleField = HarmonyLib.AccessTools.Field(
        typeof(CharacterData),
        "isInvincible"
    );

    static bool Invincible(CharacterData d) => InvincibleField?.GetValue(d) is true;

    int errors;
    int unknownEventErrors;
    int logLines;
    string endReason = "running";
    bool finished;

    ShotWriter shots;
    WitnessCamera witness;

    /// <summary>One capture at a time: a checkpoint's look turn must never land inside another shot.</summary>
    bool shooting;

    /// <summary>Set once the finish has written its <c>not taken before quit</c> lines: waiting shots give up.</summary>
    bool shotsClosed;

    readonly List<(int Index, string Step, string Tag, int Request)> waitingShots = new();

    // Per checkpoint: B fell (RPCA_Fall sets fallSeconds, Character.cs:1758) or was pal-jumped (sincePalJump resets
    // to 0, CharacterMovement.cs:629), tracked each frame because the 0.5 s samples miss both.
    bool localFell;
    bool localPalJumped;
    float lastSincePalJump = 10f;

    static double Unix => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;

    static float Now => Time.realtimeSinceStartup;

    void Start()
    {
        startTime = Unix;
        var marker = Path.Combine(Dir, MpDir.Marker);
        bool clear = MpDir.MayClear(
            Dir,
            MpDir.UnixHome(
                Environment.GetEnvironmentVariable("HOME"),
                Environment.GetEnvironmentVariable("WINEHOMEDIR")
            ),
            Directory.Exists(Dir),
            File.Exists(marker)
        );
        Directory.CreateDirectory(Dir);
        if (clear)
        {
            File.WriteAllText(marker, "");
            foreach (var old in Directory.GetFiles(Dir, Prefix + "*"))
                File.Delete(old);
            // Under a-host lobby.json is A's: A deletes the old one and writes its own, maybe before B gets here.
            // C never deletes it: B or A writes it, maybe before C gets here.
            if (!AHosts && !Third)
                File.Delete(Path.Combine(Dir, "lobby.json"));
        }
        else
            ObserverPlugin.Log.LogWarning(
                $"not deleting old {Prefix}* files in {Dir}: the test did not make that folder; use an empty one"
            );
        outPath = Path.Combine(Dir, Prefix + "observer.jsonl");
        // C takes no shots and is never asked to walk.
        if (!Third)
        {
            shots = new ShotWriter(Dir, ShotManifest.B, m => ObserverPlugin.Log.LogWarning(m));
            Harmony.CreateAndPatchAll(typeof(WalkHold), MyPluginInfo.PLUGIN_GUID);
        }
        Application.logMessageReceived += OnLog;
        PhotonNetwork.NetworkingClient.EventReceived += OnEvent;
        RpcProbe.Seen = OnRpc;
        WatchIsland();
        Write(
            new JsonLine()
                .Str("type", "start")
                .Num("t", Unix)
                .Str("game", Application.version)
                .Str("dir", Dir)
                .Str(
                    "role",
                    Third ? "c"
                        : AHosts ? MpRole.AHost
                        : "b-host"
                )
        );
        Write(
            new JsonLine()
                .Str("type", "save")
                .Num("t", Unix)
                .Str("when", "start")
                .Str("path", ProgressGuard.SavePath)
                .Str("fingerprint", ProgressGuard.SaveAtStart.ToString())
        );
        StartPeakXR();
        StartCoroutine(Flow());
    }

    void Update()
    {
        var c = Character.localCharacter;
        if (c == null)
            return;
        var d = c.data;
        localFell |= d.fallSeconds > 0f;
        localPalJumped |= d.sincePalJump < lastSincePalJump;
        lastSincePalJump = d.sincePalJump;
    }

    void OnDestroy()
    {
        witness?.Destroy();
        shots?.Destroy();
        RemoveTestProp();
        Application.logMessageReceived -= OnLog;
        PhotonNetwork.NetworkingClient.EventReceived -= OnEvent;
        RpcProbe.Seen = null;
        StopWatchingIsland();
    }

    IEnumerator Flow()
    {
        // Title: the main page with its Host button (MainMenuMainPage.cs:43 PlayButton) and no load running.
        MainMenuMainPage page;
        float end = Now + 180f;
        while (
            (page = FindAnyObjectByType<MainMenuMainPage>()) == null
            || !page.isActiveAndEnabled
            || LoadingScreenHandler.loading
        )
        {
            if (Now > end)
            {
                Finish("title not reached in 180 s");
                yield break;
            }
            yield return null;
        }
        yield return new WaitForSecondsRealtime(5f);
        yield return AHosts || Third ? JoinLobby() : HostLobby(page);
        if (finished)
            yield break;
        if (StartsIsland)
            StartCoroutine(StartIsland());

        float joinedAt = -1f;
        float nextSample = 0f;
        float nextPoll = 0f;
        float nextLean = 0f;
        end = Now + JoinWaitMinutes * 60f;
        while (!finished)
        {
            if (Now >= nextSample)
            {
                nextSample = Now + SampleInterval;
                SampleCopies();
                if (SampleAll() && joinedAt < 0f)
                {
                    joinedAt = Now;
                }
            }
            if (modded && Now >= nextLean)
            {
                nextLean = Now + LeanInterval;
                SampleLean(FirstRemote());
            }
            if (copyWindow != null)
                SampleCopy(FirstRemote());
            if (Now >= nextPoll)
            {
                nextPoll = Now + PollInterval;
                FlushLines();
                yield return PollCheckpoints();
                if (!Third)
                    PollRequests();
                if (DoneWritten())
                {
                    Finish("vr side done");
                    yield break;
                }
            }
            if (joinedAt >= 0f)
                end = MpRunLimit.End(joinedAt, lastCheckpointAt);
            if (Now > end)
            {
                Finish(joinedAt < 0f ? "nobody joined" : "time limit");
                yield break;
            }
            yield return null;
        }
    }

    /// <summary>B hosts (the default role): a Friends lobby from the title's Host button, then <c>lobby.json</c> for A
    /// and <see cref="lobbyTime"/> from now. A timeout ends the run through <see cref="Finish"/>.</summary>
    IEnumerator HostLobby(MainMenuMainPage page)
    {
        // The VR client joins by lobby id; the default InviteOnly maps to a Private lobby (LobbyTypeSetting.cs:34,
        // SteamLobbyAPI.cs:78-81) that Steam opens to invites only. Friends is the settings menu's other choice.
        var handler = GameHandler.Instance.SettingsHandler;
        var lobbyType = handler.GetSetting<LobbyTypeSetting>();
        if (lobbyType.Value != LobbyTypeSetting.LobbyType.Friends)
        {
            lobbyType.SetValue(LobbyTypeSetting.LobbyType.Friends, handler, false);
            Note("lobby type set to Friends (saved, as the settings menu does)");
        }

        // Host: PlayClicked (MainMenuMainPage.cs:47, :228) -> StartMultiplayerLobby (:250) ->
        // NetCode.Matchmaking.CreateLobby (:271) -> SteamLobbyHandler.OnLobbyCreated (SteamLobbyHandler.cs:396) loads the
        // Airport (:419); NetworkConnector creates the Photon room (NetworkConnector.cs:143-153).
        page.PlayButton.onClick.Invoke();
        Note("host clicked");
        var lobbies = GameHandler.GetService<SteamLobbyHandler>();
        CSteamID lobby;
        float end = Now + 240f;
        while (
            !SceneManager.GetActiveScene().name.Contains("Airport", StringComparison.Ordinal)
            || LoadingScreenHandler.loading
            || !PhotonNetwork.InRoom
            || PhotonNetwork.OfflineMode
            || Character.localCharacter == null
            || !lobbies.InSteamLobby(out lobby)
        )
        {
            if (Now > end)
            {
                Finish("hosted room not ready in 240 s");
                yield break;
            }
            yield return null;
        }
        yield return new WaitForSecondsRealtime(2f);

        lobbyTime = Unix;
        var lobbyJson = new JsonLine()
            .Str("lobbyId", lobby.m_SteamID.ToString(CultureInfo.InvariantCulture))
            .Str(
                "hostSteamId",
                SteamUser.GetSteamID().m_SteamID.ToString(CultureInfo.InvariantCulture)
            )
            .Num("time", lobbyTime)
            .Str("room", PhotonNetwork.CurrentRoom.Name)
            .Str("peakVersion", SteamMatchmaking.GetLobbyData(lobby, "PeakVersion"))
            .Str("game", Application.version)
            .ToString();
        var tmp = Path.Combine(Dir, "lobby.json.tmp");
        File.WriteAllText(tmp, lobbyJson + "\n");
        File.Move(tmp, Path.Combine(Dir, "lobby.json"));
        Write(new JsonLine().Str("type", "lobby").Num("t", lobbyTime).Raw("lobby", lobbyJson));
    }

    /// <summary>
    /// <c>-mprole a-host</c>: B joins the lobby A hosts, as A joins B's by default (SelfTestRunner.MpTest.cs
    /// <c>MpJoin</c>). It waits for a <c>lobby.json</c> A wrote after B started (<see cref="MpRole.TryReadLobby"/>),
    /// refuses a shared Steam account (the host drops lobby chat from its own account, SteamLobbyHandler.cs:222-225,
    /// so the room ID would never come), takes A's host time as <see cref="lobbyTime"/> so the checkpoint, request and
    /// done-marker filters keep only A's run, then <c>SteamLobbyHandler.TryJoinLobby</c> (:374) requests the lobby
    /// data, compares <c>PeakVersion</c> (:306, :332-349), joins (:357) and asks the host for the Photon room
    /// (NetworkConnector.cs:158-170). The island is A's to load as master (AirportCheckInKiosk.cs:117-152): B never
    /// loads one either way. A timeout or a refusal ends the run through <see cref="Finish"/> with the reason.
    /// C (<see cref="Third"/>) joins the same way, whichever side hosts.
    /// </summary>
    IEnumerator JoinLobby()
    {
        var path = Path.Combine(Dir, "lobby.json");
        var waiting = Third
            ? FormattableString.Invariant(
                $"waiting for a lobby.json written after {startTime:0.###}; start C before the host writes lobby.json (before B hosts, or before A hosts under -mprole a-host)"
            )
            : FormattableString.Invariant(
                $"waiting for a lobby.json written after {startTime:0.###}; start A after B"
            );
        string line;
        ulong lobbyId;
        double hostTime;
        float end = Now + JoinWaitMinutes * 60f;
        float nextNote = 0f;
        while (!MpRole.TryReadLobby(line = ReadLobby(path), startTime, out lobbyId, out hostTime))
        {
            if (Now > end)
            {
                Finish(waiting);
                yield break;
            }
            if (Now >= nextNote)
            {
                nextNote = Now + 10f;
                Note(waiting);
            }
            yield return new WaitForSecondsRealtime(1f);
        }
        var host = JsonLine.ReadString(line, "hostSteamId");
        var me = SteamUser.GetSteamID().m_SteamID.ToString(CultureInfo.InvariantCulture);
        if (me == host)
        {
            Finish(
                $"this client and the host share Steam account {host}; restart this side's Steam client"
            );
            yield break;
        }
        lobbyTime = hostTime;
        var lobby = new CSteamID(lobbyId);
        var lobbies = GameHandler.GetService<SteamLobbyHandler>();
        lobbies.TryJoinLobby(lobby);
        Note($"joining the host's lobby {lobbyId}");
        var ours = new BuildVersion(Application.version).ToMatchmaking();
        CSteamID current;
        end = Now + 240f;
        while (
            !SceneManager.GetActiveScene().name.Contains("Airport", StringComparison.Ordinal)
            || LoadingScreenHandler.loading
            || !PhotonNetwork.InRoom
            || PhotonNetwork.OfflineMode
            || Character.localCharacter == null
            || !lobbies.InSteamLobby(out current)
            || current != lobby
        )
        {
            if (Now > end)
            {
                Finish(
                    $"A's Airport room not joined in 240 s (lobby version {SteamMatchmaking.GetLobbyData(lobby, "PeakVersion")}, ours {ours})"
                        + (
                            Third
                                ? "; C's Steam account must be a Steam friend of the host's: the lobby is Friends-only"
                                : ""
                        )
                );
                yield break;
            }
            yield return null;
        }
        var theirs = SteamMatchmaking.GetLobbyData(lobby, "PeakVersion");
        var master = PhotonNetwork.MasterClient?.UserId;
        Write(
            new JsonLine()
                .Str("type", "lobby")
                .Num("t", lobbyTime)
                .Raw("lobby", line.Trim())
                .Str("role", Third ? "c" : MpRole.AHost)
                .Str("lobbyVersion", theirs)
                .Str("localVersion", ours)
                .Bool("masterIsHost", master != null && master == host)
        );
        if (theirs != ours)
            Finish($"version mismatch: lobby {theirs}, ours {ours}");
        else if (master != host)
            Finish($"the master {master} is not the host {host}");
        else
            Note($"joined the host's lobby {lobbyId}, version {ours}, master is the host");
    }

    /// <summary>The <c>lobby.json</c> text, or null while it is missing or being replaced.</summary>
    static string ReadLobby(string path)
    {
        try
        {
            return File.Exists(path) ? ReadShared(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ samples

    /// <summary>Logs a join line for every remote character and a sample of the one FirstRemote picks (A); true when
    /// any remote is present.</summary>
    bool SampleAll()
    {
        // One pick per pass: in the three-client run B's samples (and mp-check's checks on them) stay on A, never C.
        var first = FirstRemote();
        bool any = false;
        foreach (var c in Character.AllCharacters)
        {
            if (c == null || c.IsLocal || c.isBot)
                continue;
            any = true;
            var owner = c.refs.view.Owner;
            int actor = owner != null ? owner.ActorNumber : -1;
            if (seenActors.Add(actor))
            {
                Write(
                    new JsonLine()
                        .Str("type", "join")
                        .Num("t", Unix)
                        .Num("actor", actor)
                        .Str("userId", owner?.UserId)
                        .Str("name", c.characterName)
                        .Str("scene", SceneManager.GetActiveScene().name)
                );
            }
            if (c != first)
                continue;
            samples++;
            Write(Snapshot(new JsonLine().Str("type", "sample").Num("t", Unix), c));
        }
        SampleFlat(first);
        return any;
    }

    /// <summary>What vanilla shows of a remote character: Character.cs:273/:275 Center/Head, CharacterData lookValues
    /// (:77), currentItem (:417), climbing (:118-124), carry (:239-265), passedOut/fallSeconds (:18-20, :230), the hand
    /// IK targets CharacterAnimations.ConfigureIK writes (Character.cs:87/:89, CharacterAnimations.cs:390-408).</summary>
    JsonLine Snapshot(JsonLine j, Character c)
    {
        var d = c.data;
        var item = d.currentItem;
        var refs = c.refs;
        j.Num("actor", refs.view.Owner != null ? refs.view.Owner.ActorNumber : -1)
            .Str("scene", SceneManager.GetActiveScene().name)
            .Raw("pos", V(c.Center))
            .Raw("head", V(c.Head))
            .Raw("look", "[" + F(d.lookValues.x) + "," + F(d.lookValues.y) + "]")
            .Str("item", item != null ? item.name : null)
            .Num("itemId", item != null ? item.itemID : -1)
            .Str("itemState", item != null ? item.itemState.ToString() : null)
            .Bool("usingPrimary", item != null && item.isUsingPrimary)
            .Bool("usingSecondary", item != null && item.isUsingSecondary)
            .Num("cast", item != null ? item.castProgress : 0f)
            .Bool("grounded", d.isGrounded)
            .Bool("sprinting", d.isSprinting)
            .Bool("crouching", d.isCrouching)
            .Bool("reaching", d.isReaching)
            .Bool("climbing", d.isClimbing)
            .Bool("ropeClimbing", d.isRopeClimbing)
            .Bool("vineClimbing", d.isVineClimbing)
            .Bool("carried", d.isCarried)
            .Bool("carrying", d.carriedPlayer != null)
            .Bool("passedOut", d.passedOut)
            .Bool("fullyPassedOut", d.fullyPassedOut)
            .Bool("dead", d.dead)
            .Num("fallSeconds", d.fallSeconds)
            // A's hunger as B sees it (SyncStatusesRPC, CharacterAfflictions.cs:1119): eat must lower it.
            .Num(
                "hunger",
                refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Hunger)
            )
            // The no-hunger effect has one source, a lit campfire (Campfire.cs:243-248), and the beach has one lit as the
            // level loads (Light_Rpc on Campfire_Flame in all four b62 rounds). What refuses a rise on this copy: SetAll takes the synced statuses through AddStatus
            // (CharacterAfflictions.cs:1177-1206, :718, :745, :753), so a copy with one of these keeps its old, lower value.
            .Str(
                "hungerHeld",
                !refs.afflictions.canGetHungry ? "no-hunger effect"
                    : Invincible(d) ? "invincible"
                    : c.statusesLocked ? "statuses locked"
                    : null
            )
            .Bool("emoteWheel", d.usingEmoteWheel)
            .Raw(
                "ikLeft",
                refs.IKHandTargetLeft != null ? V(refs.IKHandTargetLeft.position) : "null"
            )
            .Raw(
                "ikRight",
                refs.IKHandTargetRight != null ? V(refs.IKHandTargetRight.position) : "null"
            )
            // The idle A's copy plays here (SetCharacterIdle_RPC, CharacterCustomization.cs:705): vr.314-peer-idle.
            .Num("idle", IdleIndex(c.refs.animations))
            .Num("ev151", Count(151))
            .Num("events", TotalEvents());
        EyeFields(j, c);
        PoseFields(j, c);
        return j;
    }

    static readonly int EyePosition = Shader.PropertyToID("_EyePosition");

    /// <summary>The pupil offset B draws on a character (<c>eye</c>, the material value PlayerEyeLook.Update writes,
    /// PlayerEyeLook.cs:111-115) and that character's own limits (<c>eyeMax</c>, XMax and YMax, :40-43): mp-check compares
    /// them with the gaze A sent (vr.632-peer-gaze, #303).</summary>
    static void EyeFields(JsonLine j, Character c)
    {
        var look = c.GetComponentInChildren<PlayerEyeLook>();
        var eyes = look != null ? look.eyeRenderers : null;
        var eye = eyes != null ? Array.Find(eyes, x => x != null) : null;
        if (eye == null)
            return;
        var at = eye.material.GetVector(EyePosition);
        j.Raw("eye", "[" + F(at.x) + "," + F(at.y) + "]")
            .Raw("eyeMax", "[" + F(look.XMax) + "," + F(look.YMax) + "]");
    }

    // ------------------------------------------------------------------ checkpoints

    IEnumerator PollCheckpoints()
    {
        var path = Path.Combine(Dir, "a-checkpoints.jsonl");
        if (!File.Exists(path))
            yield break;
        string[] lines;
        try
        {
            lines = ReadShared(path).Split('\n');
        }
        catch (IOException)
        {
            yield break;
        }
        // The last element is the unfinished line (or empty after the final newline).
        checkpointLines.Sync(lines);
        for (; checkpointLines.Next < lines.Length - 1; checkpointLines.Next++)
        {
            var line = lines[checkpointLines.Next];
            if (!JsonLine.TryReadNumber(line, "t", out var t) || t < lobbyTime)
                continue;
            // C only counts A's progress for the run limit: no snapshot, no shot.
            if (Third)
            {
                checkpoints++;
                lastCheckpointAt = Now;
                continue;
            }
            var id = JsonLine.ReadString(line, "name") ?? "unnamed";
            yield return Checkpoint(id, line);
        }
    }

    IEnumerator Checkpoint(string name, string aLine)
    {
        // A step's copy windows end with its checkpoint.
        EndCopyWindow();
        checkpoints++;
        lastCheckpointAt = Now;
        var remote = FirstRemote();
        var local = Character.localCharacter;
        var j = new JsonLine().Str("type", "checkpoint").Str("name", name).Num("t", Unix);
        j.Bool("remotePresent", remote != null);
        if (remote != null)
            Snapshot(j, remote);
        if (JsonLine.TryReadNumber(aLine, "itemId", out var id) && id >= 0)
            j.Raw("groundItems", GroundItems((ushort)id, remote));
        if (local != null)
        {
            j.Raw("localPos", V(local.Center))
                .Num("localLastConsumed", local.data.lastConsumedItem)
                .Num(
                    "localHunger",
                    local.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Hunger)
                )
                // A friend's reach clears Web on the helped client (CharacterGrabbing.Reach, :247-276).
                .Num(
                    "localWeb",
                    local.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Web)
                )
                .Num("localSinceGrab", local.data.sinceGrabFriend)
                // Player.backpackSlot (Player.cs:21): still worn after A held it from behind.
                .Bool("localPack", local.player != null && !local.player.backpackSlot.IsEmpty())
                // vr.586: B was not eaten by A's cannibal hold (GetEaten → DieInstantly, CharacterInteractible.cs:183-192).
                .Bool("localDead", local.data.dead);
        }
        j.Bool("localFell", localFell)
            .Bool("localPalJumped", localPalJumped)
            .Raw("openLuggage", OpenLuggage());
        localFell = localPalJumped = false;
        j.Raw("rpcs", "[" + string.Join(",", rpcsSince) + "]");
        rpcsSince.Clear();
        Write(j);
        var status = JsonLine.ReadString(aLine, "status");
        yield return ShootA(
            checkpoints,
            name,
            "checkpoint",
            status?.ToUpperInvariant(),
            -1,
            0,
            turn: true
        );
    }

    /// <summary>Where every open case stands, for mp-check to find each one A opened. The host drops
    /// opened cases from <c>Luggage.ALL_LUGGAGE</c> (Luggage.cs:92, :112), so every Luggage is read by its state
    /// (Luggage.cs:37). Once per checkpoint.</summary>
    static string OpenLuggage()
    {
        var sb = new StringBuilder("[");
        foreach (var lug in FindObjectsByType<Luggage>(FindObjectsSortMode.None))
            if (lug.IsOpen)
                sb.Append(sb.Length > 1 ? "," : "").Append(V(lug.transform.position));
        return sb.Append(']').ToString();
    }

    /// <summary>
    /// B's pictures of A: the screen as B sees it (<c>peer</c>) and A's character from the side and the front, all
    /// in <c>b-shots.jsonl</c> with B's view angle off A. A checkpoint (<paramref name="turn"/>) first turns B's look to
    /// A, as a mouse would, and waits up to 0.5 s for it to settle within 5 degrees; a peer request leaves B's look
    /// alone, since B's head can be part of the scene A judges. Captures run one at a time.
    /// </summary>
    IEnumerator ShootA(
        int index,
        string step,
        string tag,
        string result,
        int request,
        double askedAt,
        bool turn
    )
    {
        var wait = (index, step, tag, request);
        shots.Enqueued();
        waitingShots.Add(wait);
        while (shooting && !shotsClosed)
            yield return null;
        // The finish already wrote this one's "not taken before quit" line.
        if (shotsClosed)
            yield break;
        shooting = true;
        waitingShots.Remove(wait);
        // Still queued until its captures are issued (they raise Pending): the quit's drain must not see zero mid-shot.
        try
        {
            var remote = FirstRemote();
            var local = Character.localCharacter;
            var cam =
                MainCamera.instance != null ? MainCamera.instance.GetComponent<Camera>() : null;
            if (turn && remote != null && local != null)
            {
                // CharacterMovement.cs:286-288 adds input to lookValues; HelperFunctions.cs:183 LookToEuler maps x to yaw,
                // y to pitch up.
                var to = remote.Center - local.Head;
                if (to.sqrMagnitude > 0.01f)
                {
                    to.Normalize();
                    local.data.lookValues = new Vector2(
                        Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg,
                        Mathf.Clamp(Mathf.Asin(to.y) * Mathf.Rad2Deg, -85f, 85f)
                    );
                }
                float until = Now + 0.5f;
                yield return null;
                while (Now < until && AngleOff(cam, remote) > 5f)
                    yield return null;
            }
            yield return new WaitForEndOfFrame();
            float angle = AngleOff(cam, remote);
            double lag = request >= 0 ? Unix - askedAt : 0;
            JsonLine Meta(string view)
            {
                var m = ShotWriter.Meta(index, step, tag, view).Num("angle", angle);
                if (result != null)
                    m.Str("result", result);
                if (request >= 0)
                    m.Num("request", request).Num("lag", lag);
                return m;
            }
            shots.CaptureScreenNow(
                ShotManifest.ImageName("b-", index, step, tag, "peer"),
                index,
                Meta("peer").Raw("cam", ShotWriter.Cam(cam))
            );
            if (remote == null || cam == null)
                yield break;
            witness ??= new WitnessCamera(cam);
            witness.Match(cam, cam);
            for (int v = 0; v < 2; v++)
            {
                var view = v == 0 ? "peer-side" : "peer-front";
                var meta = Meta(view);
                witness.Place(remote, remote.data.lookDirection_Flat, v == 0 ? 90f : 0f, meta);
                witness.Shoot(
                    shots,
                    ShotManifest.ImageName("b-", index, step, tag, view),
                    index,
                    meta
                );
            }
        }
        finally
        {
            shooting = false;
            shots.Dequeued();
        }
    }

    static float AngleOff(Camera cam, Character remote) =>
        cam != null && remote != null
            ? Vector3.Angle(cam.transform.forward, remote.Center - cam.transform.position)
            : -1f;

    /// <summary>A peer shot request: shoot, then ack, so A's request line is answered only once the capture ran.</summary>
    IEnumerator ShotRequest(int id, string line, double askedAt)
    {
        MpRequest.TryReadIndex(line, out int index);
        yield return ShootA(
            index,
            MpRequest.ReadStep(line) ?? "none",
            MpRequest.ReadTag(line) ?? "shot",
            null,
            id,
            askedAt,
            turn: false
        );
        Answer(id, MpRequest.Shot, !shotsClosed, shotsClosed ? "not taken before quit" : "shot");
    }

    /// <summary>World positions of ground items of one kind (Item.cs:103 ALL_ITEMS, :286 itemState), nearest the remote
    /// player first, at most 8.</summary>
    static string GroundItems(ushort itemId, Character near)
    {
        var found = new List<Vector3>();
        foreach (var item in Item.ALL_ITEMS)
        {
            if (item != null && item.itemID == itemId && item.itemState == ItemState.Ground)
                found.Add(item.Center());
        }
        if (near != null)
        {
            var at = near.Center;
            found.Sort((a, b) => (a - at).sqrMagnitude.CompareTo((b - at).sqrMagnitude));
        }
        var sb = new StringBuilder("[");
        for (int i = 0; i < found.Count && i < 8; i++)
            sb.Append(i > 0 ? "," : "").Append(V(found[i]));
        return sb.Append(']').ToString();
    }

    // ------------------------------------------------------------------ requests

    /// <summary>
    /// The VR side's requests (<see cref="MpRequest"/>), each done once to our own character with what the game
    /// itself offers: its console command, its own RPCs on our view, or our own input, as a player at the keyboard
    /// could. Answered in <c>b-acks.jsonl</c> and logged as a <c>request</c> line.
    /// </summary>
    void PollRequests()
    {
        var path = Path.Combine(Dir, MpRequest.RequestFile);
        if (!File.Exists(path))
            return;
        string[] lines;
        try
        {
            lines = ReadShared(path).Split('\n');
        }
        catch (IOException)
        {
            return;
        }
        requestLines.Sync(lines);
        for (; requestLines.Next < lines.Length - 1; requestLines.Next++)
        {
            if (
                !MpRequest.TryRead(lines[requestLines.Next], out int id, out var what, out double t)
                || t < lobbyTime
            )
                continue;
            if (what == MpRequest.Shot)
            {
                if (!finished)
                    StartCoroutine(ShotRequest(id, lines[requestLines.Next], t));
                continue;
            }
            if (what == MpRequest.ArmEdge)
            {
                if (!finished)
                    StartCoroutine(ArmEdgeRequest(id, t));
                continue;
            }
            if (what == MpRequest.CopyWindow)
            {
                var window = MpRequest.ReadTag(lines[requestLines.Next]);
                CopyRequest(MpRequest.ReadStep(lines[requestLines.Next]), window);
                Answer(id, what, true, window ?? "closed");
                continue;
            }
            bool ok;
            string note;
            try
            {
                ok = Execute(what, lines[requestLines.Next], out note);
            }
            catch (Exception e)
            {
                ok = false;
                note = e.GetType().Name + ": " + e.Message;
            }
            Answer(id, what, ok, note);
        }
    }

    void Answer(int id, string what, bool ok, string note)
    {
        var ack = MpRequest.Ack(id, what, ok, note, Unix);
        Write(new JsonLine().Str("type", "request").Num("t", Unix).Raw("ack", ack));
        try
        {
            File.AppendAllText(Path.Combine(Dir, MpRequest.AckFile), ack + "\n");
        }
        catch (IOException e)
        {
            ObserverPlugin.Log.LogWarning("ack write failed: " + e.Message);
        }
    }

    bool Execute(string what, string line, out string note)
    {
        var c = Character.localCharacter;
        note = "";
        if (c == null)
        {
            note = "no local character";
            return false;
        }
        switch (what)
        {
            case MpRequest.PassOut:
                // The game's console command (Character.cs:986): Starve, then RPCA_PassOut.
                if (c.data.passedOut || c.data.dead)
                {
                    note = "already down";
                    return true;
                }
                Character.PassOut();
                // A body wakes 3 s after passing out once its statuses sum under 1 (Character.HandlePassedOut,
                // :574-579). Hunger is refused under a NoHunger buff (CharacterAfflictions.canGetHungry, :211; the
                // campfire's, Campfire.cs:246): MP run 13's host woke the moment A lifted it, and the carry dropped
                // it (CharacterCarrying.Update, :29-31). Injury fills the rest, so the host stays out.
                var afflictions = c.refs.afflictions;
                bool hunger = afflictions.statusSum >= 1f;
                if (!hunger)
                    afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Injury, 1f);
                float sum = afflictions.statusSum;
                note =
                    (hunger ? "passed out" : "passed out (Hunger refused, Injury added)")
                    + ", statuses "
                    + F(sum);
                return sum >= 1f;
            case MpRequest.Web:
                // CharacterAfflictions.AddStatus (:712), as a spider's web does; the game refuses it in the airport.
                bool webbed = c.refs.afflictions.AddStatus(
                    CharacterAfflictions.STATUSTYPE.Web,
                    0.6f
                );
                note = webbed ? "webbed" : "the game refused Web (airport?)";
                return webbed;
            case MpRequest.Wake:
                // ClearAllStatus (CharacterAfflictions.cs:1427), then the revive RPC the game's own revives send
                // (RPCA_ReviveAtPosition, Character.cs:1802) where the body lies.
                c.refs.afflictions.ClearAllStatus(excludeCurse: false, excludePetrify: false);
                if (c.data.dead || c.data.passedOut)
                    c.refs.view.RPC("RPCA_ReviveAtPosition", RpcTarget.All, c.Center, false, -1);
                note = "awake";
                return true;
            case MpRequest.StandOn:
                // The game's own warp RPC on our view (Character.cs:1822), onto the VR player's head.
                var vr = FirstRemote();
                if (vr == null)
                {
                    note = "no remote player";
                    return false;
                }
                if (!MayWarp(out note))
                    return false;
                c.refs.view.RPC("WarpPlayerRPC", RpcTarget.All, vr.Head + Vector3.up * 0.6f, false);
                note = "warped onto " + vr.characterName;
                return true;
            case MpRequest.StandAt:
                if (!MpRequest.TryReadPoint(line, out double sx, out double sy, out double sz))
                {
                    note = "no point in the request";
                    return false;
                }
                if (!MayWarp(out note))
                    return false;
                var at = new Vector3((float)sx, (float)sy, (float)sz);
                note = FormattableString.Invariant(
                    $"warped {Vector3.Distance(c.Center, at):0.0} m to {at}"
                );
                c.refs.view.RPC("WarpPlayerRPC", RpcTarget.All, at, false);
                return true;
            case MpRequest.HangBelow:
                return HangBelow(c, line, out note);
            case MpRequest.WarpRemote:
                return WarpRemote(line, out note);
            case MpRequest.StartClimb:
                return StartClimb(c, out note);
            case MpRequest.WearPack:
                return WearPack(c, out note);
            case MpRequest.SpawnItem:
                return SpawnItem(line, out note);
            case MpRequest.Ping:
                return Ping(c, line, out note);
            case MpRequest.WalkInto:
                var to = FirstRemote();
                if (to == null)
                {
                    note = "no remote player";
                    return false;
                }
                WalkHold.Until = Time.time + WalkHold.Seconds;
                note = "walking into " + to.characterName;
                return true;
            case MpRequest.TestProp:
                return TestProp(line, out note);
            case MpRequest.TestPropOff:
                RemoveTestProp();
                note = "test prop removed";
                return true;
            default:
                note = "unknown request";
                return false;
        }
    }

    bool DoneWritten()
    {
        var path = Path.Combine(Dir, "a-done.json");
        if (!File.Exists(path))
            return false;
        try
        {
            return JsonLine.TryReadNumber(ReadShared(path), "t", out var t) && t >= lobbyTime;
        }
        catch (IOException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------------ listeners

    void OnEvent(EventData ev)
    {
        eventCounts.TryGetValue(ev.Code, out int n);
        eventCounts[ev.Code] = n + 1;
        OnPoseEvent(ev.Code);
    }

    void OnRpc(string method, Component at, object[] args)
    {
        rpcCounts.TryGetValue(method, out int n);
        rpcCounts[method] = n + 1;
        if (at is PointPinger pinger && args != null && args.Length > 0 && args[0] is Vector3 point)
            StartCoroutine(PingProbeLine(pinger, point));
        var c = at != null ? at.GetComponentInParent<Character>() : null;
        if (c == null && at is Item item)
            c = item.holderCharacter;
        var j = new JsonLine()
            .Str("name", method)
            .Num("t", Unix)
            .Num(
                "actor",
                c != null && c.refs.view.Owner != null ? c.refs.view.Owner.ActorNumber : -1
            )
            .Bool("local", c != null && c.IsLocal)
            .Str("on", at != null ? at.name : null);
        // pal-jump: B's own clock as A's jump arrives; the boost needs it under 0.3 s (CharacterMovement.cs:1021, #108).
        var me = Character.localCharacter;
        if (method == "JumpRpc" && c != null && !c.IsLocal && me != null)
            j.Num("localSinceStood", me.data.sinceStandOnPlayer)
                .Bool("localStoodOnIt", me.data.lastStoodOnPlayer == c)
                .Raw("localPos", V(me.Center));
        var a = new StringBuilder("[");
        for (int i = 0; args != null && i < args.Length; i++)
        {
            a.Append(i > 0 ? "," : "");
            a.Append(
                args[i] switch
                {
                    Vector3 v => V(v),
                    float f => F(f),
                    int k => k.ToString(CultureInfo.InvariantCulture),
                    byte b => b.ToString(CultureInfo.InvariantCulture),
                    bool b => b ? "true" : "false",
                    string s => new JsonLine().Str("s", s).ToString(),
                    _ => "null",
                }
            );
        }
        j.Raw("args", a.Append(']').ToString());
        var text = j.ToString();
        if (rpcsSince.Count < MaxRpcsPerCheckpoint)
            rpcsSince.Add(text);
        Write(new JsonLine().Str("type", "rpc").Raw("rpc", text));
    }

    void OnLog(string condition, string stackTrace, LogType type)
    {
        if (finished)
            return;
        // CustomCommandListener.cs:57-60 is the game's only complaint about an event code it does not know.
        bool unknown =
            condition != null
            && condition.Contains("No registered packages for code", StringComparison.Ordinal);
        if (unknown)
            unknownEventErrors++;
        // The game's own race on a friend's join, with or without PeakXR: the run id is read before the host wrote it
        // (RunManager.GetRunId, RunManager.cs:209-217). Logged, not counted.
        bool joinRace =
            type == LogType.Exception
            && stackTrace != null
            && stackTrace.Contains("RunManager.GetRunId", StringComparison.Ordinal);
        if (joinRace)
            joinRaces++;
        else if (type == LogType.Exception)
        {
            exceptions++;
            if (firstExceptions.Count < 20)
                firstExceptions.Add(FirstLine(condition) + " @ " + FirstLine(stackTrace));
        }
        else if (type is LogType.Error or LogType.Assert)
            errors++;
        else if (!unknown)
            return;
        if (logLines++ < MaxLogLines)
        {
            Write(
                new JsonLine()
                    .Str("type", "log")
                    .Num("t", Unix)
                    .Str("level", type.ToString())
                    .Str("text", FirstLine(condition))
                    .Str("at", FirstLine(stackTrace))
            );
        }
    }

    // ------------------------------------------------------------------ finish

    void Finish(string reason)
    {
        if (finished)
            return;
        finished = true;
        endReason = reason;
        var events = new StringBuilder("{");
        foreach (var kv in eventCounts)
            events
                .Append(events.Length > 1 ? "," : "")
                .Append('"')
                .Append(kv.Key)
                .Append("\":")
                .Append(kv.Value);
        var rpcs = new JsonLine();
        foreach (var kv in rpcCounts)
            rpcs.Num(kv.Key, kv.Value);
        // The quicksave must be exactly as B found it (ProgressGuard).
        var saveEnd = FileFingerprint.Of(ProgressGuard.SavePath);
        Write(
            new JsonLine()
                .Str("type", "save")
                .Num("t", Unix)
                .Str("when", "end")
                .Str("path", ProgressGuard.SavePath)
                .Str("fingerprint", saveEnd.ToString())
        );
        var exc = new StringBuilder("[");
        for (int i = 0; i < firstExceptions.Count; i++)
            exc.Append(i > 0 ? "," : "").Append(new JsonLine().Str("e", firstExceptions[i]));
        var summary = new JsonLine()
            .Str("endReason", endReason)
            .Num("t", Unix)
            .Num("lobbyTime", lobbyTime == double.MaxValue ? double.NaN : lobbyTime)
            .Num("remotePlayersSeen", seenActors.Count)
            .Num("samples", samples)
            .Num("checkpoints", checkpoints)
            .Num("event151", Count(151))
            .Raw(
                "ride",
                new JsonLine()
                    .Num("updates", RideProbe.Updates)
                    .Num("bytes", RideProbe.Bytes)
                    .Num("actor", RideProbe.Actor)
                    .ToString()
            )
            .Num("eventsTotal", TotalEvents())
            .Raw("eventCounts", events.Append('}').ToString())
            .Raw("rpcCounts", rpcs.ToString())
            .Num("exceptions", exceptions)
            .Num("joinRaces", joinRaces)
            .Num("errors", errors)
            .Num("unknownEventErrors", unknownEventErrors)
            .Raw("firstExceptions", exc.Append(']').ToString())
            .Str("saveStart", ProgressGuard.SaveAtStart.ToString())
            .Str("saveEnd", saveEnd.ToString())
            .Bool("saveSame", saveEnd.Same(ProgressGuard.SaveAtStart));
        SummaryFlat(summary);
        try
        {
            File.WriteAllText(
                Path.Combine(Dir, Prefix + "summary.json"),
                summary.ToString() + "\n"
            );
        }
        catch (IOException e)
        {
            ObserverPlugin.Log.LogError("cannot write the summary: " + e.Message);
        }
        ObserverPlugin.Log.LogInfo($"done ({reason}); quitting once the shots are on disk");
        StartCoroutine(QuitAfterShots());
    }

    /// <summary>Waits up to 10 s for shots in flight, gives each one still waiting a <c>not taken before quit</c>
    /// line, then quits.</summary>
    IEnumerator QuitAfterShots()
    {
        if (shots != null)
        {
            yield return shots.Drain(10f);
            foreach (var (index, step, tag, request) in waitingShots)
            {
                shots.Dequeued();
                var meta = ShotWriter.Meta(index, step, tag, "peer");
                if (request >= 0)
                    meta.Num("request", request);
                shots.AppendError(index, meta, "not taken before quit");
            }
            waitingShots.Clear();
            shotsClosed = true;
            ObserverPlugin.Log.LogInfo(
                $"shots: {shots.Written} files, {shots.Bytes / (1024.0 * 1024.0):0.0} MB, {shots.NotWritten} not written"
            );
        }
        Application.Quit();
        // Quit can hang under Proton after the files are written.
        new System.Threading.Thread(() =>
        {
            System.Threading.Thread.Sleep(5000);
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        })
        {
            IsBackground = true,
        }.Start();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The game takes a WarpPlayerRPC only from the master (Character.cs:1867-1876) and drops any other without
    /// telling its sender: under <c>-mprole a-host</c> B refuses the request instead of acking a warp that never came
    /// (#347).</summary>
    static bool MayWarp(out string note)
    {
        bool may = PhotonNetwork.IsMasterClient;
        note = may ? "" : "B is not the master: the game refuses its WarpPlayerRPC";
        return may;
    }

    /// <summary><see cref="MpRequest.WarpRemote"/>: the game's warp RPC on A's own view, sent by B, the master
    /// (Character.cs:1867-1876 refuses it from anyone else), so A and B's copy of A both move.</summary>
    static bool WarpRemote(string line, out string note)
    {
        var vr = FirstRemote();
        if (vr == null)
        {
            note = "no remote player";
            return false;
        }
        if (!MpRequest.TryReadPoint(line, out double x, out double y, out double z))
        {
            note = "no point in the request";
            return false;
        }
        if (!MayWarp(out note))
            return false;
        var to = new Vector3((float)x, (float)y, (float)z);
        vr.refs.view.RPC("WarpPlayerRPC", RpcTarget.All, to, false);
        note = FormattableString.Invariant(
            $"warped {vr.characterName} {Vector3.Distance(vr.Center, to):0.0} m to {to}"
        );
        return true;
    }

    /// <summary>
    /// The game's warp RPC on our view (Character.cs:1824) onto the face below the VR player's lip, found the way A's
    /// lip search finds it (SelfTestRunner.MpReachOut.cs <c>Lip</c>): stepping out along A's look from A's ground, the
    /// first spot whose down cast drops 1.5-5 m, then from 1.5 m under A's ground (at least 0.5 m above the lower
    /// ground) a cast back toward A onto the face. Every cast starts in open air past the lip. The old cast started a fixed 2.5 m under A and 1 m out, which
    /// is inside the rock whenever A stands back from the edge or the face leans out (MP run 13, #95). Along the
    /// lip's outward direction when the request carries it (A measured it), else A's look: in MP run 14 the look
    /// found no drop below a lip A had found. Out to 4 m: A may stop up to 0.6 m back from its lip spot, itself 0.7 m
    /// short of the drop. From the lip's ground point when the request carries it (A measured it there), else from the
    /// ground under A as seen here: in MP run 16 A stood 1.98 m from its lip and this search found no drop (#95).
    /// </summary>
    static bool HangBelow(Character c, string line, out string note)
    {
        var vr = FirstRemote();
        if (vr == null)
        {
            note = "no remote player";
            return false;
        }
        if (!MayWarp(out note))
            return false;
        bool given = MpRequest.TryReadDirection(line, out double dx, out double dz);
        var look = given ? new Vector3((float)dx, 0f, (float)dz) : vr.data.lookDirection_Flat;
        look.y = 0f;
        if (look.sqrMagnitude < 1e-4f)
        {
            note = "the remote player has no flat look";
            return false;
        }
        look.Normalize();
        int mask = HelperFunctions.terrainMapMask;
        const QueryTriggerInteraction ignore = QueryTriggerInteraction.Ignore;
        bool fromLip = MpRequest.TryReadPoint(line, out double px, out double py, out double pz);
        Vector3 ground;
        if (fromLip)
            ground = new Vector3((float)px, (float)py, (float)pz);
        else if (Physics.Raycast(vr.Center, Vector3.down, out var feet, 3f, mask, ignore))
            ground = feet.point;
        else
        {
            note = "no ground under the remote player";
            return false;
        }
        float deepest = 0f,
            deepestAt = 0f;
        int faceMissed = 0;
        for (float outBy = 0.25f; outBy <= 4f; outBy += 0.25f)
        {
            var above = ground + look * outBy + Vector3.up * 0.5f;
            if (!Physics.Raycast(above, Vector3.down, out var low, 6f, mask, ignore))
                continue;
            float drop = ground.y - low.point.y;
            if (drop > deepest)
            {
                deepest = drop;
                deepestAt = outBy;
            }
            if (drop > 5f)
                break;
            // About 2.5 m under A's centre as before (inside the game's 4 m reach), never under the lower ground.
            var at = low.point;
            at.y = Mathf.Max(low.point.y + 0.5f, ground.y - 1.5f);
            if (drop < 1.5f)
                continue;
            if (!Physics.Raycast(at, -look, out var face, outBy + 0.5f, mask, ignore))
            {
                faceMissed++;
                continue;
            }
            c.refs.view.RPC("WarpPlayerRPC", RpcTarget.All, face.point + face.normal * 0.3f, false);
            note = FormattableString.Invariant(
                $"warped below {vr.characterName}: {drop:0.0} m drop, face {outBy:0.00} m out"
            );
            return true;
        }
        note = FormattableString.Invariant(
            $"no face below the remote player (no 1.5-5 m drop within 4 m out along {(given ? "the lip's outward" : "its look")} from {(fromLip ? "the lip point" : "its ground")} {V(ground)}; deepest drop {deepest:0.0} m at {deepestAt:0.00} m out, {faceMissed} face cast(s) missed, the remote player at {V(vr.Center)})"
        );
        return false;
    }

    /// <summary>The game's climb-start RPC on our view (CharacterClimbing.StartClimbRpc, :349), on the face between us
    /// and the VR player.</summary>
    static bool StartClimb(Character c, out string note)
    {
        var vr = FirstRemote();
        if (vr == null)
        {
            note = "no remote player";
            return false;
        }
        var to = vr.Center - c.Center;
        to.y = 0f;
        if (
            to.sqrMagnitude < 1e-4f
            || !Physics.Raycast(
                c.Center,
                to.normalized,
                out var hit,
                1.2f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            note = "no face toward the remote player";
            return false;
        }
        c.refs.view.RPC("StartClimbRpc", RpcTarget.All, hit.point, hit.normal);
        note = "climbing";
        return true;
    }

    /// <summary>
    /// A backpack on B's back the way a player gets one: the master spawns it on the ground with
    /// <c>PhotonNetwork.InstantiateItemRoom</c>, as the game's own spawners do (BerryBush.cs:31), and B wears it with the
    /// backpack wheel's own call (<c>Backpack.Wear</c>, BackpackWheel.cs:133): <c>Item.Interact</c> (Item.cs:578) sends
    /// <c>RequestPickup</c> to the master, whose <c>Player.AddItem</c> fills the backpack slot and syncs it
    /// (Player.cs:91-115). The wear waits out the pickup guard after an equip (Item.cs:580). Under <c>-mprole a-host</c>
    /// B is not the master: A spawns the pack beside B before asking, and B wears the nearest one on the ground within
    /// <see cref="PackReach"/> the same way. Not <c>GameUtils.InstantiateAndGrab</c>: on the master its
    /// <c>Item.Interact</c> (GameUtils.cs:270) is <c>Backpack</c>'s override, which opens the wheel on A's own screen
    /// (Backpack.cs:32-35) and leaves the pack on the ground.
    /// </summary>
    bool WearPack(Character c, out string note)
    {
        if (c.player == null)
        {
            note = "no player";
            return false;
        }
        if (!c.player.backpackSlot.IsEmpty())
        {
            note = "already wears a pack";
            return true;
        }
        // Player.AddItem refuses off the master (Player.cs:98); by default the observer hosts.
        if (!PhotonNetwork.IsMasterClient && !AHosts)
        {
            note = "not the master client";
            return false;
        }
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
        if (!PhotonNetwork.IsMasterClient)
        {
            Backpack near = null;
            float best = PackReach;
            foreach (var item in Item.ALL_ITEMS)
            {
                if (
                    item is Backpack b
                    && b.backpackType == BackpackSlot.BackpackType.Backpack
                    && b.itemState == ItemState.Ground
                    && b.gameObject.activeInHierarchy
                )
                {
                    float d = Vector3.Distance(b.transform.position, c.Center);
                    if (d < best)
                    {
                        best = d;
                        near = b;
                    }
                }
            }
            if (near == null)
            {
                note =
                    "A hosts: no backpack on the ground within "
                    + F(PackReach)
                    + " m for us to wear";
                return false;
            }
            c.StartCoroutine(WearSoon(near, c));
            note = "A hosts: wearing the " + near.name + " A spawned beside us";
            return true;
        }
        var go = PhotonNetwork.InstantiateItemRoom(
            prefab.gameObject.name,
            c.Center + c.data.lookDirection_Flat * 0.6f,
            Quaternion.identity
        );
        var pack = go != null ? go.GetComponent<Backpack>() : null;
        if (pack == null)
        {
            note = "spawning " + prefab.name + " failed";
            return false;
        }
        c.StartCoroutine(WearSoon(pack, c));
        note = "spawned " + prefab.name + ", wearing it";
        return true;
    }

    /// <summary>
    /// The named item on the ground about 0.7 m in front of the VR player along the request's direction, spawned by the
    /// master with <c>PhotonNetwork.InstantiateItemRoom</c> as the game's spawners do (BerryBush.cs:31), dropped from
    /// 0.3 m over the ground there so it settles where it lands (#103: the steps that need food or a small item get one
    /// at hand instead of walking off to fetch one).
    /// </summary>
    bool SpawnItem(string line, out string note)
    {
        var prefabName = MpRequest.ReadItem(line);
        var vr = FirstRemote();
        if (vr == null || string.IsNullOrEmpty(prefabName))
        {
            note = vr == null ? "no remote player" : "no item named";
            return false;
        }
        if (!PhotonNetwork.IsMasterClient)
        {
            // Under a-host A spawns its own items as master (SelfTestRunner.MpTest.cs) and never asks.
            note = AHosts ? "A hosts: A spawns items itself" : "not the master client";
            return false;
        }
        Item prefab = null;
        foreach (var item in SingletonAsset<ItemDatabase>.Instance.Objects)
        {
            if (item != null && item.gameObject.name == prefabName)
            {
                prefab = item;
                break;
            }
        }
        if (prefab == null)
        {
            note = "no " + prefabName + " in the item database";
            return false;
        }
        var dir = MpRequest.TryReadDirection(line, out double dx, out double dz)
            ? new Vector3((float)dx, 0f, (float)dz)
            : vr.data.lookDirection_Flat;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-4f)
            dir = Vector3.forward;
        var at = vr.Center + dir.normalized * 0.7f;
        if (
            Physics.Raycast(
                at + Vector3.up,
                Vector3.down,
                out var hit,
                4f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
        )
            at = hit.point + Vector3.up * 0.15f;
        var go = PhotonNetwork.InstantiateItemRoom(prefab.gameObject.name, at, Quaternion.identity);
        if (go == null)
        {
            note = "spawning " + prefabName + " failed";
            return false;
        }
        // Held still until picked up, as a level's own items lie: on a slope an Apple rolled 11.7 m off and the walk after
        // it stopped short (#119), and an item sliding under the reach missed the grip (#100). Item.cs:1179.
        go.GetComponent<Item>().SetKinematicNetworked(true, at, Quaternion.identity);
        note = "spawned " + prefabName + " in front of " + vr.characterName;
        return true;
    }

    /// <summary>B's copy of A's hollow test box (<see cref="MpRequest.TestProp"/>), or null; B's copy sampler measures
    /// how deep A's copy's held item goes into it (<c>propIn</c>).</summary>
    GameObject testProp;

    /// <summary>The box A built for vr.509b, at the request's point and level facing: a cube with its BoxCollider
    /// swapped for a concave MeshCollider on Map, as A's <c>MakeHollowProp</c> does. Local to B, as A's is to A.</summary>
    bool TestProp(string line, out string note)
    {
        if (
            !MpRequest.TryReadPoint(line, out double x, out double y, out double z)
            || !MpRequest.TryReadDirection(line, out double dx, out double dz)
        )
        {
            note = "no point or direction for the test prop";
            return false;
        }
        var dir = new Vector3((float)dx, 0f, (float)dz);
        if (dir.sqrMagnitude < 1e-4f)
        {
            note = "the test prop's direction is not level";
            return false;
        }
        RemoveTestProp();
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = "PeakXR_TestHollowProp";
        box.layer = LayerMask.NameToLayer("Map");
        DestroyImmediate(box.GetComponent<BoxCollider>());
        var mesh = box.AddComponent<MeshCollider>();
        mesh.sharedMesh = box.GetComponent<MeshFilter>().sharedMesh;
        mesh.convex = false;
        box.transform.localScale = Vector3.one * MpRequest.TestPropEdge;
        var at = new Vector3((float)x, (float)y, (float)z);
        box.transform.SetPositionAndRotation(at, Quaternion.LookRotation(dir.normalized));
        Physics.SyncTransforms();
        testProp = box;
        note = "test prop at " + V(at);
        return true;
    }

    void RemoveTestProp()
    {
        if (testProp == null)
            return;
        testProp.SetActive(false);
        Destroy(testProp);
        testProp = null;
    }

    /// <summary>The RPC PointPinger.DoPing sends for a hit (PointPinger.cs:71), at the point A asked for: DoPing aims
    /// through the screen, which nobody steers here.</summary>
    static bool Ping(Character c, string line, out string note)
    {
        if (!MpRequest.TryReadPoint(line, out double x, out double y, out double z))
        {
            note = "no point to ping";
            return false;
        }
        var at = new Vector3((float)x, (float)y, (float)z);
        if (
            !Physics.Raycast(
                at + Vector3.up * 2f,
                Vector3.down,
                out var hit,
                6f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            note = "no ground at the point to ping";
            return false;
        }
        c.refs.view.RPC("ReceivePoint_Rpc", RpcTarget.All, hit.point, hit.normal);
        note = "pinged";
        return true;
    }

    /// <summary>What a received ping became on this client, one <c>ping-probe</c> line: the marker the RPC left
    /// (PointPinger.pingInstance, :14) and whether it is drawn, read a few frames later (<c>isVisible</c> is set when a
    /// camera culls). Same fields as PeakXR's Debug.PingProbe, for a vanilla B too. Read only.</summary>
    IEnumerator PingProbeLine(PointPinger pinger, Vector3 point)
    {
        var who = pinger.character;
        var viewer = Character.localCharacter;
        var prefab =
            pinger.pointPrefab != null ? pinger.pointPrefab.GetComponent<PointPing>() : null;
        if (who == null || viewer == null || prefab == null)
            yield break;
        bool blocked = Physics.Linecast(who.Head, viewer.Head, HelperFunctions.terrainMapMask);
        float distance = Vector3.Distance(who.Head, viewer.Head);
        bool expected = PingVisibility.Shown(
            distance,
            blocked,
            prefab.visibilityFullNoneNoLos.x,
            prefab.visibilityFullNoneNoLos.y,
            prefab.NoLosVisibilityMul
        );
        bool local = who.IsLocal;
        yield return null;
        var marker = PingInstance(pinger);
        bool fresh = marker != null && (marker.transform.position - point).sqrMagnitude < 0.01f;
        var ping = fresh ? marker.GetComponent<PointPing>() : null;
        var rend = ping != null ? ping.renderer : null;
        for (int i = 0; i < 5; i++)
            yield return null;
        var cam = Camera.main;
        bool alive = rend != null && cam != null;
        var at = alive ? rend.transform.position : point;
        var view = alive ? cam.WorldToViewportPoint(at) : default;
        Write(
            new JsonLine()
                .Str("type", "ping-probe")
                .Num("t", Unix)
                .Bool("local", local)
                .Num("distance", distance)
                .Bool("blocked", blocked)
                .Bool("expected", expected)
                .Bool("marker", fresh)
                .Bool("rendererOn", alive && rend.enabled)
                .Bool("layerSeen", alive && (cam.cullingMask & (1 << rend.gameObject.layer)) != 0)
                .Num("scale", alive ? rend.transform.lossyScale.x : 0f)
                .Bool("visible", alive && rend.isVisible)
                .Bool(
                    "inView",
                    alive && view.z > 0f && view.x is >= 0f and <= 1f && view.y is >= 0f and <= 1f
                )
                .Bool(
                    "clearLine",
                    alive
                        && !Physics.Linecast(
                            cam.transform.position,
                            at + Vector3.up * 0.3f,
                            HelperFunctions.GetMask(HelperFunctions.LayerType.AllPhysical),
                            QueryTriggerInteraction.Ignore
                        )
                )
        );
    }

    /// <summary>Null, not a throw, when the game renames it: only the ping probe goes without it, never the observer.</summary>
    static readonly System.Reflection.FieldInfo PingInstanceField = HarmonyLib.AccessTools.Field(
        typeof(PointPinger),
        "pingInstance"
    );

    static GameObject PingInstance(PointPinger pinger) =>
        PingInstanceField != null ? PingInstanceField.GetValue(pinger) as GameObject : null;

    /// <summary>How far (m) from B a pack A spawned for <see cref="WearPack"/> may lie under <c>-mprole a-host</c>.</summary>
    const float PackReach = 2f;

    static IEnumerator WearSoon(Backpack pack, Character c)
    {
        yield return new WaitForSeconds(0.3f);
        if (pack != null && c != null)
            pack.Wear(c);
    }

    /// <summary>The remote the observer follows: the first with a VR PeakXR handshake (bit 16, A), else the first with
    /// any PeakXR handshake, else the first non-bot remote. B never follows vanilla C in the three-client run, even
    /// when C spawned first (<c>Character.AllCharacters</c> keeps spawn order). Allocation-free: it runs every frame.</summary>
    internal static Character FirstRemote()
    {
        Character peakxr = null;
        Character first = null;
        foreach (var c in Character.AllCharacters)
        {
            if (c == null || c.IsLocal || c.isBot)
                continue;
            var owner = c.refs.view.Owner;
            object hs = owner?.CustomProperties?[HandshakeKey];
            if (hs is int i && i > 0 && (i & (1 << 16)) != 0)
                return c;
            if (hs != null && peakxr == null)
                peakxr = c;
            if (first == null)
                first = c;
        }
        return peakxr != null ? peakxr : first;
    }

    int Count(byte code) => eventCounts.TryGetValue(code, out int n) ? n : 0;

    int TotalEvents()
    {
        int total = 0;
        foreach (var n in eventCounts.Values)
            total += n;
        return total;
    }

    void Note(string text)
    {
        ObserverPlugin.Log.LogInfo(text);
        Write(new JsonLine().Str("type", "note").Num("t", Unix).Str("text", text));
    }

    /// <summary>Lines <see cref="Buffer"/> holds back until the next <see cref="Write"/> or poll, in order.</summary>
    readonly StringBuilder pending = new();

    void Write(JsonLine line)
    {
        Buffer(line);
        FlushLines();
    }

    /// <summary>Queues a per-frame line (the copy sampler): one file open per poll, not per frame.</summary>
    void Buffer(JsonLine line) => pending.Append(line).Append('\n');

    void FlushLines()
    {
        if (pending.Length == 0)
            return;
        try
        {
            File.AppendAllText(outPath, pending.ToString());
        }
        catch (IOException e)
        {
            ObserverPlugin.Log.LogWarning("write failed: " + e.Message);
        }
        pending.Clear();
    }

    static string ReadShared(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete
        );
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    static string V(Vector3 v) => "[" + F(v.x) + "," + F(v.y) + "," + F(v.z) + "]";

    static string F(float f) =>
        float.IsNaN(f) || float.IsInfinity(f)
            ? "null"
            : f.ToString("0.###", CultureInfo.InvariantCulture);

    static string FirstLine(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        int nl = text.IndexOf('\n', StringComparison.Ordinal);
        return (nl >= 0 ? text.Substring(0, nl) : text).Trim();
    }
}

/// <summary>
/// CharacterInput.Sample (CharacterInput.cs:212), postfix: while <see cref="MpRequest.WalkInto"/> runs, our own
/// character walks toward A at <see cref="Input"/> of the stick, its look turned to A, written the way the game's bots
/// write theirs (decomp: BotToCharacterTranslator.cs:15-20). Our own character only.
/// </summary>
[HarmonyPatch(typeof(CharacterInput), "Sample")]
static class WalkHold
{
    internal const float Seconds = 2f;
    const float Input = 0.3f;

    /// <summary>Game time (<c>Time.time</c>) the walk stops.</summary>
    internal static float Until = float.NegativeInfinity;

    static void Postfix(CharacterInput __instance)
    {
        var c = Character.localCharacter;
        if (Time.time >= Until || c == null || c.input != __instance)
            return;
        var a = Observer.FirstRemote();
        if (a == null)
            return;
        var to = a.Center - c.Center;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-4f)
            return;
        __instance.movementInput = new Vector2(0f, Input);
        c.data.lookValues = new Vector2(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, 0f);
    }
}
