using System.Collections.Generic;
using Peak.Network;
using PeakXR.Core;
using PeakXR.Sandbox;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Menu;
using PeakXR.VR;
using Photon.Pun;
using TMPro;
using UnityEngine;
using Zorro.Core;
using Zorro.UI.Modal;

namespace PeakXR.UI.Guide;

/// <summary>
/// One visit to the training island: a solo session in the airport scene with <see cref="IslandBuild"/> over it, where the
/// player picks a lesson at its signpost or from Help and does the real thing. It starts from the title (from the solo
/// airport it goes there first, because the beach pieces live there), places the player, runs the lesson
/// (<see cref="LessonStation"/>, <see cref="LessonFlow"/>) and its board, puts back whoever falls into the sea, keeps the
/// statuses harmless and ends at the title. No game run starts, and <see cref="SelfTestProgressGuard.Room"/> is held from
/// start to finish, so no badge, stat or quicksave changes.
/// <para>
/// The end-of-run checks come first in every frame, as in <c>ItemRoom.OnScene</c>. A player
/// who left by a route of the game's own (the pause menu's quit, any scene change) only ends the visit: it must not quit
/// anything then, because they may already be starting a real run.
/// </para>
/// </summary>
internal sealed class TrainingRun : MonoBehaviour
{
    private const float TitleTimeout = 60f;
    private const float LoadTimeout = 120f;

    /// <summary>The title's own scripts wire its buttons in this time.</summary>
    private const float TitleSettle = 0.5f;
    private const float ArrivalSettle = 2f;
    private const float PostSeconds = 0.5f;

    /// <summary>Under this the move stick is at rest.</summary>
    private const float StickAtRest = 0.1f;
    private const float StatusEvery = 0.25f;
    private const float StatusLimit = 0.65f;

    private enum Stage : byte
    {
        /// <summary>From the solo airport back to the title.</summary>
        ToTitle,

        /// <summary>Play Solo was pressed; until the island stands.</summary>
        Loading,

        /// <summary>On the island, until the loading has been over for a while.</summary>
        Settling,
        Island,
        Leaving,
    }

    private readonly struct Signpost
    {
        public readonly LessonId Lesson;
        public readonly IslandSpot Spot;
        public readonly DwellButton Dwell;

        public Signpost(LessonId lesson)
        {
            Lesson = lesson;
            Spot = TrainingIsland.Post(lesson);
            Dwell = new DwellButton(PostSeconds);
        }
    }

    internal static TrainingRun Current { get; private set; }

    internal static bool Running => Current != null;

    private readonly List<Signpost> posts = new();
    private readonly HashSet<LessonId> finished = new();
    private Stage stage;
    private float deadline;
    private bool quitSent;
    private float settled;
    private bool checkedPlace;
    private IslandKit kit;
    private IslandBuild island;
    private LessonBoard campBoard;
    private LessonStation station;
    private LessonPhase lastPhase;
    private int lastIndex;
    private float statusIn;

    // The one way the player is moved: a wanted spot, then the warp, then the landing.
    private bool placing;
    private bool landing;
    private IslandSpot wanted;

    /// <summary>The lesson that starts once the player has landed.</summary>
    private LessonId? waiting;

    internal LessonFlow Flow { get; } = new();

    /// <summary>The running lesson's board; null without a lesson.</summary>
    internal LessonBoard Board { get; private set; }

    internal LessonBoard CampBoard => campBoard;

    internal IslandBuild Island => island;

    /// <summary>The player stands on the island and may start a lesson.</summary>
    internal bool Open => stage == Stage.Island && !placing && !landing;

    /// <summary>How often the player was placed, for the self-test.</summary>
    internal int Placements { get; private set; }

    // ---- starting ----

    /// <summary>Whether the offline solo airport can be entered from here, or is here.</summary>
    internal static PracticeEntry Entry() =>
        PracticeStart.Decide(
            PhotonNetwork.InRoom,
            PhotonNetwork.OfflineMode,
            GuideScene.Title,
            GuideScene.Airport && Character.localCharacter != null,
            LoadingScreenHandler.loading,
            NetworkingUtilities.EnteringRoom
        );

    /// <summary>Starts a visit, at the campfire or at <paramref name="lesson"/>; during one, takes the player there. False
    /// when it cannot (the caller plays the refusal cue).</summary>
    internal static bool Begin(LessonId? lesson)
    {
        if (Running)
            return Current.Take(lesson);
        if (!VRSession.Active || ItemRoom.Current != null)
            return false;
        // On the island it would answer InPlace: the scene is the airport.
        var entry = Entry();
        if (entry == PracticeEntry.Refused)
            return false;
        IslandKit copied = null;
        if (entry == PracticeEntry.FromTitle && !PressPlaySolo(out copied))
            return false;
        var go = new GameObject("PeakXR_TrainingRun");
        DontDestroyOnLoad(go);
        var run = Current = go.AddComponent<TrainingRun>();
        SelfTestProgressGuard.Room = true;
        run.waiting = lesson;
        run.kit = copied;
        if (copied != null)
            run.Enter(Stage.Loading, LoadTimeout);
        else
            run.Enter(Stage.ToTitle, TitleTimeout);
        // Whoever has found the island needs no offer of it.
        GuideFeature.Offered.Value = true;
        Plugin.Log.LogInfo(
            $"[ui.guide] training island: starting ({entry}, {lesson?.ToString() ?? "campfire"})"
        );
        return true;
    }

    /// <summary>The kit is copied while the title is still there.</summary>
    private static bool PressPlaySolo(out IslandKit copied)
    {
        copied = IslandKit.Capture();
        if (SoloSession.PlaySolo())
            return true;
        Plugin.Log.LogWarning("[ui.guide] Play Solo did not start; no training island");
        copied.Destroy();
        copied = null;
        return false;
    }

    private bool Take(LessonId? lesson)
    {
        if (stage is not (Stage.Settling or Stage.Island))
            return false;
        GamePause.ClosePause();
        EndLesson();
        waiting = lesson;
        PlaceAt(lesson);
        return true;
    }

    private void Enter(Stage next, float seconds)
    {
        stage = next;
        deadline = Time.unscaledTime + seconds;
        settled = 0f;
        quitSent = false;
    }

    /// <summary>Ends the lesson and goes back to the title.</summary>
    internal void Leave()
    {
        if (stage == Stage.Leaving)
            return;
        Plugin.Log.LogInfo("[ui.guide] training island: leaving for the title");
        waiting = null;
        EndLesson();
        Enter(Stage.Leaving, TitleTimeout);
    }

    private void OnDestroy()
    {
        // These two come first and depend on nothing: with the guard still held, the player's next real run would save
        // nothing.
        if (Current == this)
            Current = null;
        SelfTestProgressGuard.Room = false;

        Board?.Destroy();
        campBoard?.Destroy();
        island?.Destroy();
        kit?.Destroy();
        // Last, and guarded: these reach the game's network objects, and the scene may be half torn down.
        try
        {
            station?.Exit();
            island?.DestroyFire();
            if (stage is Stage.Island or Stage.Leaving)
                FreshRunData();
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogWarning($"[ui.guide] training island cleanup: {e.Message}");
        }
        Plugin.Log.LogInfo("[ui.guide] training island closed");
    }

    // ---- each frame ----

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;
        if (Ended())
            return;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        island.Tick(dt);
        bool landed = TickPlace(c, rig);
        if (stage == Stage.Settling)
            Settle(c, rig, dt);
        if (!landed || placing || stage == Stage.Leaving)
            return;
        if (TrainingIsland.InWater(c.Center.y - TrainingIsland.Centre.Y))
        {
            Plugin.Log.LogInfo("[ui.guide] training island: out of the sea and back on land");
            PlaceAt(waiting ?? Flow.Lesson?.Id);
            return;
        }
        if (stage != Stage.Island)
            return;
        if (c.data.dead)
        {
            // Nothing here should be able to; and the game's own revive reads a map the airport has not
            // (ReconnectData.cs:98).
            Plugin.Log.LogWarning("[ui.guide] the player died on the training island");
            Leave();
            return;
        }
        if (waiting is { } next)
        {
            waiting = null;
            StartLesson(next);
        }
        KeepUp(c, dt);
        TickPosts(c, dt);
        TickBoards(rig, dt);
        if (stage == Stage.Island && station != null)
            TickLesson(dt);
    }

    /// <summary>Whether the visit is over, is not on the island yet, or ended just now. Before anything else in the frame,
    /// and before anything reads the character.</summary>
    private bool Ended()
    {
        // Never online: a room that is not offline ends it on the spot, without touching the session.
        if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
        {
            Plugin.Log.LogWarning("[ui.guide] online room: training island ended");
            Destroy(gameObject);
            return true;
        }
        if (stage == Stage.Leaving)
        {
            WaitForTitle();
            return true;
        }
        if (stage != Stage.ToTitle)
            CloseConnectionPopup();
        if (island == null)
        {
            if (!VRSession.Active)
            {
                Plugin.Log.LogInfo("[ui.guide] VR ended: no training island");
                Destroy(gameObject);
            }
            else if (Time.unscaledTime > deadline)
                GiveUp($"still {stage} at its deadline");
            else if (stage == Stage.ToTitle)
                GoToTitle();
            else
                Arrive();
            return true;
        }
        if (!GuideScene.Airport || !PhotonNetwork.InRoom)
        {
            // The pause menu's quit or a scene change. Only clean up: see the class comment.
            Plugin.Log.LogInfo("[ui.guide] training island: the player left by another way");
            Destroy(gameObject);
            return true;
        }
        string gone =
            !VRSession.Active ? "VR ended"
            : Character.localCharacter == null ? "no character"
            : VRRig.Instance == null || VRRig.Instance.Head == null ? "no rig"
            : null;
        if (gone == null)
            return false;
        // Without the island the player would fall into the hall, so this one does go to the title.
        Plugin.Log.LogInfo("[ui.guide] training island: " + gone);
        Leave();
        return true;
    }

    /// <summary>The title's question whether to connect again or play offline (MainMenuPageHandler.cs:93,
    /// MainMenuMainPage.cs:364) outlives the title, and it can still come while Play Solo loads. The visit is offline
    /// already, which is what PLAY OFFLINE sets. Back at the title the game asks again when it cannot connect. Any other
    /// popup stays: closing the one about an old version quits the game (MainMenuPageHandler.cs:63).</summary>
    private static void CloseConnectionPopup()
    {
        if (!Modal.IsOpen)
            return;
        // By the line under the title: the notice about a restricted account has PLAY OFFLINE over it too
        // (GameHandler.cs:328-345, MainMenuMainPage.cs:386). The last child: the popup before it goes at the frame's end.
        var header = Modal.Instance.headerParent;
        var under =
            header.childCount > 0
                ? header.GetChild(header.childCount - 1).GetComponentInChildren<TMP_Text>()
                : null;
        if (under == null || under.text != LocalizedText.GetText("TRYCONNECTAGAIN"))
            return;
        Modal.CloseModal();
        Plugin.Log.LogInfo("[ui.guide] connection popup closed: the training island is offline");
    }

    private void GiveUp(string why)
    {
        Plugin.Log.LogWarning("[ui.guide] training island not opened: " + why);
        CueAudio.Play(CueSound.Refused, InFront(), 1f);
        Destroy(gameObject);
    }

    /// <summary>Where a cue about nothing in the world sounds.</summary>
    internal static Vector3 InFront()
    {
        var rig = VRRig.Instance;
        return rig != null && rig.Head != null
            ? rig.Head.position + rig.Head.forward * 0.6f
            : Vector3.zero;
    }

    // ---- the way there and back ----

    private void GoToTitle()
    {
        if (!quitSent)
        {
            if (LoadingScreenHandler.loading)
                return;
            quitSent = true;
            SoloSession.QuitToTitle();
            return;
        }
        settled = AtTitle ? settled + Time.unscaledDeltaTime : 0f;
        if (settled < TitleSettle)
            return;
        if (PressPlaySolo(out kit))
            Enter(Stage.Loading, LoadTimeout);
        else
            GiveUp("Play Solo did not start");
    }

    private static bool AtTitle =>
        GuideScene.Title && !LoadingScreenHandler.loading && !NetworkingUtilities.EnteringRoom;

    /// <summary>Behind the loading screen, as soon as there is somebody to place: the first thing the player sees is the
    /// island.</summary>
    private void Arrive()
    {
        var rig = VRRig.Instance;
        if (
            !GuideScene.Airport
            || !PhotonNetwork.InRoom
            || Character.localCharacter == null
            || rig == null
            || rig.Head == null
        )
            return;
        island = IslandBuild.Build(kit, transform);
        foreach (var lesson in LessonStation.Existing)
            posts.Add(new Signpost(lesson));
        ShowCampBoard();
        Enter(Stage.Settling, LoadTimeout);
        PlaceAt(waiting);
    }

    /// <summary>
    /// Until the loading has been over for <see cref="ArrivalSettle"/>. Only then the airport's mark comes off the player,
    /// which lets statuses work: <c>RunManager.Start</c> waits for the end of the loading and reads that mark once
    /// (RunManager.cs:77-86). Taken off too early, it starts a real run.
    /// </summary>
    private void Settle(Character c, VRRig rig, float dt)
    {
        if (LoadingScreenHandler.loading || c.warping || placing)
        {
            settled = 0f;
            return;
        }
        if (!checkedPlace)
        {
            // Once: the game places and turns the player too while it loads.
            checkedPlace = true;
            var off = c.Center - IslandBuild.World(wanted);
            off.y = 0f;
            float turned = Mathf.Abs(Mathf.DeltaAngle(rig.Head.eulerAngles.y, wanted.Yaw));
            if (off.magnitude > 1f || turned > 45f)
                PlaceAt(waiting);
        }
        settled += dt;
        if (settled < ArrivalSettle || placing)
            return;
        GuideFeature.InAirport(c.refs.afflictions) = false;
        FreshRunData();
        stage = Stage.Island;
        Plugin.Log.LogInfo("[ui.guide] training island open");
    }

    /// <summary>The game counts opened suitcases, shot ropes and the like per run in tables it only makes when a scout
    /// starts on a level (CharacterSpawner.cs:232); in the airport before the first run there are none, and the count
    /// throws (AchievementManager.cs:616, :646). Made anew after the visit too, so nothing counted here is left when the
    /// progress guard goes.</summary>
    private static void FreshRunData()
    {
        var counts = Singleton<AchievementManager>.Instance;
        if (counts != null)
            counts.InitRunBasedValues();
    }

    private void WaitForTitle()
    {
        if (!quitSent && !GuideScene.Title && !LoadingScreenHandler.loading)
        {
            quitSent = true;
            SoloSession.QuitToTitle();
        }
        // Nothing of it at the title, not for a frame.
        if (island != null && !GuideScene.Airport)
        {
            island.Destroy();
            campBoard?.Destroy();
            campBoard = null;
        }
        bool late = Time.unscaledTime > deadline;
        if (!AtTitle && !late)
            return;
        if (late)
            Plugin.Log.LogWarning("[ui.guide] the title did not come back in time");
        Destroy(gameObject);
    }

    // ---- placing the player ----

    /// <summary>Asks for the player at a lesson's standing spot, or at the campfire.</summary>
    private void PlaceAt(LessonId? lesson)
    {
        wanted = lesson is { } id ? TrainingIsland.Stand(id) : IslandBuild.CampStand;
        placing = true;
    }

    /// <summary>
    /// True once the player stands where they were asked to be. One warp at a time, the game's own included: a second one
    /// stops the first halfway (Character.cs:1907-1917). The game locks the statuses until a warp ends, so whatever clears
    /// or stages them has to wait for the landing.
    /// </summary>
    private bool TickPlace(Character c, VRRig rig)
    {
        if (c.warping)
            return false;
        if (placing)
        {
            placing = false;
            landing = true;
            Placements++;
            var look = Vector3.ProjectOnPlane(rig.Head.forward, Vector3.up);
            var way = Quaternion.Euler(0f, wanted.Yaw, 0f) * Vector3.forward;
            rig.RotateYaw(Vector3.SignedAngle(look, way, Vector3.up));
            var spot = IslandBuild.World(wanted) + Vector3.up * 0.1f;
            if (!SandboxActions.Warp(c, SandboxActions.CentreOver(c, spot)))
                Leave();
            return false;
        }
        if (landing)
        {
            landing = false;
            SpendPosts();
            station?.Landed();
        }
        return true;
    }

    /// <summary>Whoever stands at a post now did not walk there to choose its lesson.</summary>
    private void SpendPosts()
    {
        foreach (var post in posts)
            post.Dwell.Spend();
    }

    // ---- on the island ----

    /// <summary>Statuses are real here, but they never knock the player out.</summary>
    private void KeepUp(Character c, float dt)
    {
        statusIn -= dt;
        if (statusIn > 0f)
            return;
        statusIn = StatusEvery;
        if (c.refs.afflictions.statusSum <= StatusLimit)
            return;
        SandboxActions.ClearAll(c);
        station?.Restage();
    }

    /// <summary>Standing at a signpost starts its lesson, once per visit to its circle. Only the distance on the ground says
    /// who is in the circle: a jump or a pushed stick stops the count and never ends the visit.</summary>
    private void TickPosts(Character c, float dt)
    {
        bool still =
            c.data.isGrounded
            && c.input.movementInput.magnitude <= StickAtRest
            && !GUIManager.InPauseMenu;
        var at = c.Center;
        LessonId? chosen = null;
        foreach (var post in posts)
        {
            float x = at.x - TrainingIsland.Centre.X - post.Spot.X;
            float z = at.z - TrainingIsland.Centre.Z - post.Spot.Z;
            bool inside = x * x + z * z < TrainingIsland.PostRadius * TrainingIsland.PostRadius;
            if (
                post.Dwell.Tick(inside, still ? dt : 0f)
                && !(
                    Flow.Phase is LessonPhase.Step or LessonPhase.Confirm
                    && Flow.Lesson.Id == post.Lesson
                )
            )
                chosen = post.Lesson;
        }
        if (chosen is { } lesson)
            StartLesson(lesson);
    }

    private void TickBoards(VRRig rig, float dt)
    {
        campBoard.SeenFrom(rig.Head.position);
        Board?.SeenFrom(rig.Head.position);
        if (campBoard.Cross.Tick(rig, dt))
        {
            CueAudio.Play(CueSound.Notice, campBoard.Cross.Position, 1f);
            Leave();
            return;
        }
        if (Board == null)
            return;
        if (!Board.TipsShown && Board.Skip.Tick(rig, dt))
        {
            CueAudio.Play(CueSound.Notice, Board.Skip.Position, 1f);
            Plugin.Log.LogInfo($"[ui.guide] lesson step {Flow.Step?.Id} skipped");
            Flow.Skip();
        }
        if (Board.Cross.Tick(rig, dt))
        {
            CueAudio.Play(CueSound.Notice, Board.Cross.Position, 1f);
            EndLesson();
        }
    }

    // ---- lessons ----

    private void StartLesson(LessonId id)
    {
        EndLesson();
        var c = Character.localCharacter;
        SandboxActions.EmptyPlayer(c);
        SandboxActions.ClearAll(c);
        c.AddStamina(1f);
        SpendPosts();
        Flow.Start(id);
        station = LessonStation.Create(id);
        station.Open();
        Board = new LessonBoard(Flow.Lesson, station.Shortfall, transform);
        lastPhase = LessonPhase.None;
        Plugin.Log.LogInfo($"[ui.guide] lesson {id} started");
    }

    /// <summary>Stops the lesson wherever it is, tips included, and takes its things off the player and the station. Does
    /// nothing without one.</summary>
    internal void EndLesson()
    {
        if (station == null)
            return;
        Plugin.Log.LogInfo($"[ui.guide] lesson {Flow.Lesson.Id} ended at {Flow.Phase}");
        station.Exit();
        station = null;
        if (Character.localCharacter != null)
            SandboxActions.EmptyPlayer(Character.localCharacter);
        SpendPosts();
        Flow.Stop();
        Board.Destroy();
        Board = null;
        ShowCampBoard();
    }

    private void ShowCampBoard()
    {
        campBoard?.Destroy();
        campBoard = new LessonBoard(LessonStation.Existing, finished, transform);
    }

    private void TickLesson(float dt)
    {
        Flow.Tick(dt);
        station.Tick();
        while (Flow.Phase == LessonPhase.Step && !station.Offers(Flow.Step.Id))
        {
            Plugin.Log.LogInfo($"[ui.guide] lesson step {Flow.Step.Id} cannot be done, skipped");
            Flow.Skip();
        }
        if (Flow.Phase != lastPhase || Flow.Index != lastIndex)
            OnPhase();
        if (Flow.Phase == LessonPhase.Step)
        {
            var step = Flow.Step.Id;
            bool done = station.Done(step, dt);
            Board.Progress(Flow.Progress(done ? 1f : station.Partial));
            if (done)
            {
                Flow.Succeed();
                // Now: a long frame may end the pause before the next look at the phase, and the step would not begin anew.
                OnPhase();
            }
            else if (station.Target is { } target)
                HintPlates.Show(
                    VRInput.LeftHanded ? HintSlot.CoachLeft : HintSlot.CoachRight,
                    target.Text,
                    target.Point,
                    target.Radius
                );
        }
    }

    private void OnPhase()
    {
        lastPhase = Flow.Phase;
        lastIndex = Flow.Index;
        switch (Flow.Phase)
        {
            case LessonPhase.Step:
                Plugin.Log.LogInfo(
                    $"[ui.guide] lesson step {Flow.Step.Id}, done {Flow.Times} of {Flow.Step.Times}"
                );
                station.Begin(Flow.Step);
                Board.Show(Flow.Index);
                break;
            case LessonPhase.Confirm:
                Board.Count(Flow.Index, Flow.Times, Flow.Step.Times);
                if (Flow.Times == Flow.Step.Times)
                    Board.Finish(Flow.Index);
                CueAudio.Play(CueSound.WouldWork, InFront(), 1f);
                UIHaptics.Play(true, HapticVocabulary.Tick);
                UIHaptics.Play(false, HapticVocabulary.Tick);
                break;
            case LessonPhase.Done:
                if (Flow.Completed == Flow.Lesson.Steps.Count)
                    finished.Add(Flow.Lesson.Id);
                station.Over();
                Board.Progress(1f);
                Board.ShowTips();
                CueAudio.Play(CueSound.Notice, InFront(), 1f);
                break;
        }
    }
}
