using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Peak;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.Interact.Climb;
using PeakXR.Interact.Lights;
using PeakXR.Interact.Physical;
using PeakXR.Inventory;
using PeakXR.Social;
using PeakXR.UI.Common;
using PeakXR.UI.Guide;
using PeakXR.UI.Settings;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.Sandbox;

/// <summary>
/// The training island (ui.guide), on the title after <c>vr.665</c>: the island itself with its signposts and the sea
/// (vr.700), First steps from Help to its tips (vr.701), Hands and items twice in a row (vr.702), Climbing
/// (vr.703), Camp (vr.704), Team (vr.705), Tools (vr.706), and both ways out (vr.707). Each step enters the island by itself,
/// so any of them can run alone, and <see cref="TutorialCleanup"/> leaves one that is still open.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The title's Play Solo and the airport's load.</summary>
    const float IslandOpens = 170f;

    /// <summary>How far off its height a landed body may stand (m).</summary>
    const float LandingSlack = 0.15f;

    IEnumerator TrainingSteps()
    {
        yield return VRStep("vr.700-training-island", 420f, IslandStep());
        yield return TrainingCleanup();
        yield return VRStep("vr.701-training-first-steps", 360f, FirstStepsStep());
        yield return TrainingCleanup();
        yield return VRStep("vr.702-training-hands", 480f, HandsLessonStep());
        yield return TrainingCleanup();
        yield return VRStep("vr.703-training-climbing", 480f, ClimbingLessonStep());
        yield return TrainingCleanup();
        yield return VRStep("vr.704-training-camp", 480f, CampLessonStep());
        yield return TrainingCleanup();
        yield return VRStep("vr.705-training-team", 600f, TeamLessonStep());
        yield return TrainingCleanup();
        yield return VRStep("vr.706-training-tools", 480f, ToolsLessonStep());
        yield return TrainingCleanup();
        yield return VRStep("vr.707-training-leave", 480f, LeaveIslandStep());
        yield return TrainingCleanup();
    }

    /// <summary>Also after a step that timed out, which skips its own end.</summary>
    IEnumerator TrainingCleanup()
    {
        WatchLog(false);
        warpedForProp = false;
        testRope = null;
        testHandle = null;
        yield return Guard(TutorialCleanup(), Now + 100f, TutorialCleanupFailed);
        SetupRestore();
    }

    // ---------------------------------------------------------------- what the log says meanwhile

    int doubleWarps;
    int exceptionsSeen;
    bool watchingLog;

    void WatchLog(bool on)
    {
        if (watchingLog == on)
            return;
        watchingLog = on;
        doubleWarps = exceptionsSeen = 0;
        if (on)
            Application.logMessageReceived += CountLog;
        else
            Application.logMessageReceived -= CountLog;
    }

    void CountLog(string text, string stack, LogType type)
    {
        // Character.WarpPlayer, when a warp cuts off another (Character.cs:1915).
        if (text.Contains("new warp before the old one", StringComparison.Ordinal))
            doubleWarps++;
        // The game's own, once whenever a room is left by its quit, with or without an island (vr.541-leave-void has it
        // too): the player goes a frame before the scout, and GUIManager.UpdateItems (GUIManager.cs:1141-1147) then hands
        // InventoryItemUI.SetItem a null it does not take (InventoryItemUI.cs:78-83).
        var c = Character.localCharacter;
        bool roomLeft =
            (c == null || c.player == null)
            && stack.Contains("InventoryItemUI.SetItem", StringComparison.Ordinal);
        if (type == LogType.Exception && !roomLeft)
            exceptionsSeen++;
    }

    // ---------------------------------------------------------------- getting there

    /// <summary>Starting the island writes the tester's saved answer to its offer: noted here, put back by
    /// <see cref="SetupRestore"/>.</summary>
    void NoteOffer()
    {
        setupSaved.Clear();
        setupSaved.Add((GuideFeature.Offered, GuideFeature.Offered.GetSerializedValue()));
        GuideFeature.Offered.Value = false;
    }

    static GuideRow IslandRowOf(LessonId? lesson) =>
        SettingsWindow.On(GuideRows.Menu) is { } window
            ? window
                .List.Items.Select(item => item.Setting)
                .OfType<GuideRow>()
                .FirstOrDefault(row => row.Action == GuideAction.Island && row.Lesson == lesson)
            : null;

    /// <summary>From the title: Help, the row's own button, the load, the landing. Fails the step when the island does not
    /// open.</summary>
    IEnumerator EnterIsland(LessonId? lesson, bool offlinePopup = false)
    {
        yield return HandsAside();
        yield return OpenTitleGuide();
        if (!stepOk)
            yield break;
        yield return AllBuilt(GuideRows.Menu);
        titlePage = FindAnyObjectByType<MainMenuMainPage>(FindObjectsInactive.Include);
        if (!PressIslandRow(lesson))
            yield break;
        yield return Until(() => TrainingRun.Running, 2f, "the row did not start the island");
        if (!stepOk)
            yield break;
        if (offlinePopup)
            OpenTitlePopup("ShowPlayOfflineModal");
        yield return Until(
            () => TrainingRun.Current == null || TrainingRun.Current.Open,
            IslandOpens,
            "the island did not open"
        );
        if (!stepOk)
            yield break;
        if (TrainingRun.Current == null)
        {
            Fail("the visit ended before the island opened (see the [ui.guide] lines)");
            yield break;
        }
        if (ConnectFailedPopup() != null || (offlinePopup && Zorro.UI.Modal.Modal.IsOpen))
        {
            Fail("the title's connection popup hangs over the island");
            yield break;
        }
        BeginHands();
        yield return Wait(0.5f);
    }

    MainMenuMainPage titlePage;

    /// <summary>One of the title page's own popups, which use nothing of the page (MainMenuMainPage.cs:362, :384).</summary>
    void OpenTitlePopup(string method)
    {
        if ((object)titlePage == null)
        {
            Fail("set-up: the title has no main page to open a popup");
            return;
        }
        GameMember.Method(typeof(MainMenuMainPage), method).Invoke(titlePage, null);
        if (!Zorro.UI.Modal.Modal.IsOpen)
            Fail("set-up: no popup from " + method);
    }

    /// <summary>The notice about a restricted account stays: only the player answers it.</summary>
    IEnumerator NoticeStays(List<string> fails)
    {
        OpenTitlePopup("ShowParentalControlModal");
        yield return Wait(1f);
        if (!Zorro.UI.Modal.Modal.IsOpen)
            fails.Add("the notice about a restricted account is closed on the island");
        else
            Zorro.UI.Modal.Modal.CloseModal();
    }

    bool PressIslandRow(LessonId? lesson)
    {
        var row = IslandRowOf(lesson);
        var button = row?.Cell != null ? row.Cell.GetComponentInChildren<Button>() : null;
        if (button == null)
        {
            Fail($"no row for {lesson?.ToString() ?? "the island"} on show in Help");
            return false;
        }
        button.onClick.Invoke();
        return true;
    }

    static Vector3 OnIsland(IslandSpot spot) => IslandBuild.World(spot);

    /// <summary>The torso's height over the island's ground under it.</summary>
    static float HeightOnIsland(Character c)
    {
        var at = c.Center;
        return at.y
            - IslandBuild.World(at.x - TrainingIsland.Centre.X, at.z - TrainingIsland.Centre.Z).y;
    }

    /// <summary>Between a signpost and the campfire, <paramref name="distance"/> from the post.</summary>
    static Vector3 BesidePost(LessonId lesson, float distance)
    {
        var post = OnIsland(TrainingIsland.Post(lesson));
        return post + Flat(IslandBuild.World(0f, 0f) - post) * distance;
    }

    static bool Running(LessonId lesson) =>
        TrainingRun.Current is { } run
        && run != null
        && run.Flow.Phase == LessonPhase.Step
        && run.Flow.Lesson.Id == lesson;

    /// <summary>Out of the post's circle and back in, then the lesson runs.</summary>
    IEnumerator TakeAtPost(LessonId lesson, string when)
    {
        yield return WarpTo(BesidePost(lesson, 3f));
        yield return WarpTo(BesidePost(lesson, 0.5f));
        yield return Until(
            () => Running(lesson),
            3f,
            $"{when}: standing at the {lesson} signpost starts no lesson"
        );
    }

    /// <summary>One jump on the spot with the jump button; what is wrong when the body stays on the ground.</summary>
    IEnumerator JumpOnSpot(List<string> fails)
    {
        var c = Character.localCharacter;
        yield return WaitFor(() => c.data.isGrounded, 2f);
        float from = c.Center.y;
        float top = from;
        bool left = false;
        Script(DomLeft).Primary = true;
        for (float end = Now + 1f; Now < end; )
        {
            if (Now > end - 0.85f)
                Script(DomLeft).Primary = false;
            left |= !c.data.isGrounded;
            top = Mathf.Max(top, c.Center.y);
            yield return null;
        }
        Script(DomLeft).Primary = false;
        yield return WaitFor(() => c.data.isGrounded, 2f);
        if (!left || top - from < 0.2f)
            fails.Add(F($"set-up: the jump left the ground {left}, {top - from:0.00} m up"));
    }

    /// <summary>Stands before a board's orb and keeps the off hand in it until <paramref name="done"/>.</summary>
    IEnumerator PressBoardOrb(TouchOrb orb, IslandSpot board, Func<bool> done, List<string> fails)
    {
        var at = orb.Position;
        // The board's yaw faces whoever reads it.
        var toward = Quaternion.Euler(0f, board.Yaw, 0f) * Vector3.forward;
        yield return WarpTo(at + toward * 0.45f);
        yield return TurnToward(at, "at the board");
        yield return MoveTo(OffLeft, () => at, 0.6f);
        if (OverReach(OffLeft) is { } far)
            fails.Add("the board's orb: " + far);
        yield return WaitFor(done, 3f);
        yield return HandsRelease();
    }

    // ---------------------------------------------------------------- vr.700

    /// <summary>
    /// vr.700: from the Help row to the island, with nothing missing and no game run started; a signpost starts its lesson
    /// once per visit to its circle, jumps included; the tips stay while the player stays; the sea
    /// gives the player back; a second start right after a first wins. No warp cuts off another. Shots of the island, the
    /// campfire and each post.
    /// </summary>
    IEnumerator IslandStep()
    {
        const LessonId first = LessonId.FirstSteps;
        var fails = new List<string>();
        var notes = new List<string>();
        NoteOffer();
        WatchLog(true);
        yield return EnterIsland(null, offlinePopup: true);
        if (!stepOk)
            yield break;
        yield return NoticeStays(fails);
        if (!stepOk)
            yield break;
        float opened = Now;
        var run = TrainingRun.Current;
        var c = Character.localCharacter;
        if (!GuideFeature.Offered.Value)
            fails.Add("Guide.IslandOffered is still off after a start from Help");
        if (!SelfTestProgressGuard.Room)
            fails.Add("the progress guard is not held");
        if (run.Island.Missing.Count > 0)
            fails.Add("missing on the island: " + string.Join(", ", run.Island.Missing));
        if (run.Island.Posts.Count != LessonStation.Existing.Count)
            fails.Add($"{run.Island.Posts.Count} posts for {LessonStation.Existing.Count} lessons");
        if (!run.Island.FireLit)
            fails.Add("the campfire is not lit");
        var wing = IslandBuild.Root.Find("PeakXR_Training " + IslandKit.Wing);
        if (wing != null && wing.GetComponentInChildren<ParticleSystem>(true) != null)
            fails.Add("the wing still smokes");
        yield return Wait(1f);
        float stands = HeightOnIsland(c);
        float off = FlatDistance(c.Center, OnIsland(IslandBuild.CampStand));
        if (off > 1f || stands is < 0.6f or > 1.5f)
            fails.Add(F($"stands {off:0.00} m off the campfire's spot, {stands:0.00} m high"));
        notes.Add(F($"stands {stands:0.00} m high, {off:0.00} m off its spot"));

        yield return ShotAt("vr-700-campfire", OnIsland(IslandBuild.CampBoard) + Vector3.up * 1.2f);
        yield return ShotAt("vr-700-island", IslandBuild.World(0f, 0f), 45f);

        // The game sets a run's id 2 s after its start.
        yield return WaitFor(() => Now > opened + 5f, 6f);
        var runs = RunManager.Instance;
        if (runs == null)
            fails.Add("set-up: no RunManager to ask whether a run started");
        else if (runs.RunId != Guid.Empty || runs.TimeSinceRunStarted > 1f)
            fails.Add(F($"a game run started: id {runs.RunId}, {runs.TimeSinceRunStarted:0.0} s"));

        yield return TakeAtPost(first, "first visit");
        if (!stepOk)
            yield break;
        run.EndLesson();
        yield return Wait(2f);
        if (run.Flow.Phase != LessonPhase.None)
            fails.Add("the lesson starts again though the player never left its post");
        yield return JumpOnSpot(fails);
        yield return Wait(2f);
        if (run.Flow.Phase != LessonPhase.None)
            fails.Add("a jump at the post starts its lesson again");
        yield return TakeAtPost(first, "second visit");
        if (!stepOk)
            yield break;
        yield return PressBoardOrb(
            run.Board.Cross,
            TrainingIsland.Board(first),
            () => run.Flow.Phase == LessonPhase.None,
            fails
        );
        if (run.Flow.Phase != LessonPhase.None)
            fails.Add("a hand in the cross orb does not end the lesson");

        yield return TipsStay(run, first, fails);
        if (!stepOk)
            yield break;
        yield return IntoTheSea(run, null, stands, fails);
        yield return Restarts(run, first, fails);
        yield return IntoTheSea(run, first, stands, fails);
        run.EndLesson();

        for (int i = 0; i < run.Island.Posts.Count; i++)
        {
            var lesson = LessonStation.Existing[i];
            yield return WarpTo(BesidePost(lesson, 2.2f));
            yield return ShotAt(
                "vr-700-post-" + lesson,
                run.Island.Posts[i].position + Vector3.up * 1.4f
            );
        }
        if (doubleWarps > 0)
            fails.Add($"{doubleWarps} warps cut off the one before");
        notes.Add($"{run.Placements} placements");
        Conclude(fails, notes);
    }

    /// <summary>Every step skipped with the player at the post: the tips are there 2 s later, and after a jump.</summary>
    IEnumerator TipsStay(TrainingRun run, LessonId lesson, List<string> fails)
    {
        yield return TakeAtPost(lesson, "for the tips");
        if (!stepOk)
            yield break;
        for (int i = run.Flow.Lesson.Steps.Count; i > 0; i--)
        {
            run.Flow.Skip();
            yield return Frames(2);
        }
        yield return Wait(2f);
        if (run.Flow.Phase != LessonPhase.Done || !run.Board.TipsShown)
            fails.Add("the tips do not stay for a player who stays at the post");
        yield return JumpOnSpot(fails);
        yield return Wait(2f);
        if (run.Flow.Phase != LessonPhase.Done)
            fails.Add("a jump at the post takes the tips away");
        run.EndLesson();
    }

    /// <summary>The body in the sea is back on land within 3 s, by one placement, standing as it did; a running lesson goes on
    /// at the same step.</summary>
    static IEnumerator IntoTheSea(
        TrainingRun run,
        LessonId? lesson,
        float stands,
        List<string> fails
    )
    {
        var c = Character.localCharacter;
        string where = lesson?.ToString() ?? "campfire";
        int before = run.Placements,
            step = run.Flow.Index;
        // Past the shallows, where a scout still stands with the body's centre out of the water.
        var sea = IslandBuild.World(-16f, 28f);
        sea.y = TrainingIsland.Centre.Y - 0.6f;
        SandboxActions.Warp(c, sea);
        yield return WaitFor(() => !c.warping, 3f);
        yield return WaitFor(() => run.Placements > before && run.Open, 3f);
        if (run.Placements != before + 1 || !run.Open)
            fails.Add(
                $"{where}: {run.Placements - before} placements out of the sea, on land {run.Open}"
            );
        yield return Wait(1f);
        var spot = lesson is { } id ? TrainingIsland.Stand(id) : IslandBuild.CampStand;
        float off = FlatDistance(c.Center, OnIsland(spot)),
            high = HeightOnIsland(c) - stands;
        if (off > 1f || Mathf.Abs(high) > LandingSlack)
            fails.Add(F($"{where}: out of the sea {off:0.00} m off its spot, {high:0.00} m high"));
        if (lesson != null && (run.Flow.Phase != LessonPhase.Step || run.Flow.Index != step))
            fails.Add($"{where}: the sea moved the lesson from step {step} to {run.Flow.Index}");
    }

    /// <summary>A second start in the frame after a first: the second lesson runs, from its first step.</summary>
    static IEnumerator Restarts(TrainingRun run, LessonId lesson, List<string> fails)
    {
        if (!TrainingRun.Begin(lesson))
            fails.Add("a lesson does not start on the island");
        yield return null;
        TrainingRun.Begin(LessonStation.Existing[LessonStation.Existing.Count - 1]);
        yield return null;
        TrainingRun.Begin(lesson);
        yield return WaitFor(() => Running(lesson), 6f);
        if (!Running(lesson) || run.Flow.Index != 0)
            fails.Add($"after quick starts {run.Flow.Lesson?.Id} runs at step {run.Flow.Index}");
    }

    // ---------------------------------------------------------------- vr.701

    /// <summary>
    /// vr.701: First steps from the pause menu's Help: the menu closes, the player stands at the station facing the board
    /// and step 1 runs. Standing still does nothing; then scripted hands do the six steps, each only after its own action.
    /// The board keeps its outline, its margins are even, its bar tells the progress. With the largest text the board is
    /// twice as large and its orbs are where they were.
    /// </summary>
    IEnumerator FirstStepsStep()
    {
        const LessonId lesson = LessonId.FirstSteps;
        var fails = new List<string>();
        var notes = new List<string>();
        NoteOffer();
        var scale = UIWorldFeature.Settings.TextScale;
        setupSaved.Add((scale, scale.GetSerializedValue()));
        scale.Value = 1f;
        yield return EnterIsland(null);
        if (!stepOk)
            yield break;
        var run = TrainingRun.Current;
        var c = Character.localCharacter;

        yield return OpenVRTab(SettingCatalog.GuidePage);
        if (!stepOk)
            yield break;
        yield return AllBuilt(vrTabMenu);
        if (!PressIslandRow(lesson))
            yield break;
        yield return Until(
            () => !GUIManager.InPauseMenu && Running(lesson),
            3f,
            "the lesson's row does not close the menu and start step 1 within 3 s"
        );
        if (!stepOk)
            yield break;
        float off = FlatDistance(c.Center, OnIsland(TrainingIsland.Stand(lesson)));
        float turned = Vector3.Angle(
            Flat(VRRig.Instance.Head.forward),
            Flat(OnIsland(TrainingIsland.Board(lesson)) - c.Center)
        );
        if (off > 1f || turned > 20f)
            fails.Add(F($"stands {off:0.00} m off the spot, {turned:0} deg off the board"));

        var board = run.Board;
        var outlines = Outlines(board);
        yield return Wait(2f);
        if (run.Flow.Index != 0 || run.Flow.Phase != LessonPhase.Step)
            fails.Add("standing still does the first step");
        yield return Frames(60);
        SameOutlines(board, outlines, "after 60 frames", fails);
        if (
            SameShape(outlines[0], outlines[1])
            || SameShape(outlines[0], outlines[2])
            || SameShape(outlines[1], outlines[2])
        )
            fails.Add("two of the board's plates share an outline");
        JudgeBoard(board, "first step", fails, notes);
        BarTells(run, 0f, fails);
        yield return ShotAt("vr-701-board", CentreOf(board.Plate.transform));
        yield return ShotAt("vr-701-station", CentreOf(board.Plate.transform), 3f);

        yield return PlayLesson(run, Act);
        if (!stepOk)
            yield break;
        if (run.Flow.Completed != 6 || !board.TipsShown)
            fails.Add($"{run.Flow.Completed} of 6 steps done, tips {board.TipsShown}");
        BarTells(run, 1f, fails);
        SameOutlines(board, outlines, "with the tips", fails);
        JudgeBoard(board, "tips", fails, notes);
        yield return ShotAt("vr-701-tips", CentreOf(board.Plate.transform));

        yield return BoardFromBehind(board, lesson, fails);
        yield return LargeBoard(run, lesson, fails, notes);
        Conclude(fails, notes);

        IEnumerator Act(string id, int time, Func<bool> done)
        {
            if (run.Flow.Index == 2)
            {
                BarTells(run, 2f / 6f, fails);
                SameOutlines(board, outlines, "after two steps", fails);
                JudgeBoard(board, "third step", fails, notes);
            }
            yield return DoFirstStep(id, done);
            Neutral(ref scriptLeft);
            Neutral(ref scriptRight);
        }
    }

    /// <summary>Plays the running lesson from its first step to its tips, each step as often as it asks for
    /// (<see cref="LessonStep.Times"/>). Each time must still be open 1 s after it began, with the player as the time before
    /// left them (a grip held on, a friend on the back), so nothing but <paramref name="act"/> (the step's id, which time it
    /// is, and whether it is done) can have completed it, and must be done after that. A hard step is not over before its
    /// last time. <paramref name="rest"/> lets go again after each time of one, and a shot shows the board before the
    /// last. Fails the self-test step otherwise.</summary>
    IEnumerator PlayLesson(
        TrainingRun run,
        Func<string, int, Func<bool>, IEnumerator> act,
        Func<string, IEnumerator> rest = null
    )
    {
        for (int i = 0; i < run.Flow.Lesson.Steps.Count; i++)
        {
            var step = run.Flow.Lesson.Steps[i];
            for (int n = 0; n < step.Times; n++)
            {
                string id = step.Times > 1 ? $"{step.Id} {n + 1} of {step.Times}" : step.Id;
                bool Over() =>
                    run.Flow.Phase != LessonPhase.Step
                    || run.Flow.Index != i
                    || run.Flow.Times != n;
                yield return WaitFor(() => !Over(), 4f);
                yield return Wait(1f);
                if (n > 0 && !Over() && rest != null)
                    yield return rest(step.Id);
                if (stepOk && Over())
                    Fail(
                        $"over before its action ({run.Flow.Phase} {run.Flow.Index}, done {run.Flow.Times})"
                    );
                if (stepOk && n > 0 && n == step.Times - 1)
                    yield return BoardCounts(run, step, n);
                if (stepOk)
                    yield return act(step.Id, n, Over);
                if (stepOk)
                    yield return WaitFor(Over, 1f);
                if (stepOk && !Over())
                    Fail("its action does not complete it " + stepSkip);
                if (!stepOk)
                {
                    failNote = $"lesson step {id}: {failNote}";
                    yield break;
                }
                // One frame longer than the pause after a success, with the hand still on the piton.
                if (step.Id == "hang" && n == 0)
                    System.Threading.Thread.Sleep((int)(LessonFlow.ConfirmSeconds * 1000f) + 100);
            }
            if (step.Times > 1 && rest != null)
                yield return rest(step.Id);
        }
        yield return WaitFor(() => run.Flow.Phase == LessonPhase.Done, 3f);
    }

    /// <summary>The board says how often the step was done, inside its outline, and its bar has moved on with it.</summary>
    IEnumerator BoardCounts(TrainingRun run, LessonStep step, int done)
    {
        var fails = new List<string>();
        string want = LessonTable.Counted(LessonTable.Count, done, step.Times);
        if (run.Board.CountShown(run.Flow.Index) != want)
            fails.Add($"the board counts {run.Board.CountShown(run.Flow.Index)}, want {want}");
        BarTells(
            run,
            (run.Flow.Index + (float)done / step.Times) / run.Flow.Lesson.Steps.Count,
            fails
        );
        JudgeBoard(run.Board, want, fails, new List<string>());
        // From the front.
        yield return WarpTo(OnIsland(TrainingIsland.Stand(run.Flow.Lesson.Id)));
        yield return TurnToward(CentreOf(run.Board.Plate.transform), "at the board");
        yield return ShotAt("vr-board-count-" + step.Id, CentreOf(run.Board.Plate.transform));
        if (fails.Count > 0)
            Fail(string.Join("; ", fails));
    }

    /// <summary>What a player does for a step of First steps, until <paramref name="done"/>.</summary>
    IEnumerator DoFirstStep(string step, Func<bool> done)
    {
        bool move = OffLeft,
            turn = DomLeft;
        switch (step)
        {
            case "walk":
                // Toward the fire: straight on lies the sea.
                yield return TurnToward(IslandBuild.World(0f, 0f), "to walk");
                Script(move).Stick = new Vector2(0f, 1f);
                yield return WaitFor(done, 6f);
                break;
            case "turn":
                for (int i = 0; i < 6 && !done(); i++)
                {
                    Script(turn).Stick = new Vector2(1f, 0f);
                    yield return Wait(0.3f);
                    Script(turn).Stick = Vector2.zero;
                    yield return Wait(0.3f);
                }
                break;
            case "sprint":
                yield return WarpTo(BesidePost(LessonId.FirstSteps, 0f));
                yield return TurnToward(BesidePost(LessonId.FirstSteps, 5f), "to sprint");
                Script(move).Stick = new Vector2(0f, 1f);
                Script(move).StickClick = true;
                yield return Wait(0.15f);
                if (Locomotion.LocomotionConfig.SprintToggle)
                    Script(move).StickClick = false;
                yield return WaitFor(done, 4f);
                break;
            case "crouch":
                Script(turn).StickClick = true;
                yield return Wait(0.15f);
                if (Locomotion.LocomotionConfig.CrouchToggle)
                    Script(turn).StickClick = false;
                yield return WaitFor(done, 3f);
                if (!Locomotion.LocomotionConfig.CrouchToggle)
                    break;
                // A toggled crouch would last.
                Script(turn).StickClick = true;
                yield return Wait(0.15f);
                break;
            case "menu":
                Script(true).Menu = true;
                yield return Wait(0.15f);
                Script(true).Menu = false;
                yield return WaitFor(() => GUIManager.InPauseMenu, 2f);
                yield return Wait(0.7f);
                var page = FindAnyObjectByType<PauseMenuMainPage>();
                if (page == null)
                    break;
                AimLaser(DomLeft, CentreOf(page.resumeButton.transform));
                yield return Wait(0.3f);
                yield return LaserClick(DomLeft);
                yield return WaitFor(done, 2f);
                EndGlance();
                break;
            case "recenter":
                Script(true).StickClick = Script(false).StickClick = true;
                yield return WaitFor(done, PeakXR.Rig.CameraFeature.RecenterSeconds + 1.5f);
                break;
        }
    }

    static void BarTells(TrainingRun run, float want, List<string> fails)
    {
        if (Mathf.Abs(run.Board.Shown - want) > 0.01f)
            fails.Add(F($"the bar shows {run.Board.Shown:0.00}, want {want:0.00}"));
    }

    static List<Vector2[]> Outlines(LessonBoard board)
    {
        var points = new List<Vector2>();
        var all = new List<Vector2[]>();
        foreach (var plate in board.Words.Prepend(board.Plate))
        {
            plate.Outline(points);
            all.Add(points.ToArray());
        }
        return all;
    }

    static bool SameShape(Vector2[] a, Vector2[] b)
    {
        // From the same corner: two plates of one size could share a shape at another place.
        if (a.Length != b.Length)
            return false;
        for (int i = 0; i < a.Length; i++)
            if ((a[i] - b[i]).sqrMagnitude > 0.01f)
                return false;
        return true;
    }

    static void SameOutlines(
        LessonBoard board,
        List<Vector2[]> were,
        string when,
        List<string> fails
    )
    {
        var now = Outlines(board);
        for (int i = 0; i < were.Count; i++)
            if (!SameShape(were[i], now[i]))
                fails.Add($"{when}: the outline of plate {i} changed");
    }

    /// <summary>Everything on the board lies inside its crooked outline, and the four margins are the same within 4
    /// units; no text runs out of its box.</summary>
    void JudgeBoard(LessonBoard board, string when, List<string> fails, List<string> notes)
    {
        var plate = board.Plate.rectTransform;
        var outline = new List<Vector2>();
        board.Plate.Outline(outline);
        var box = plate.rect;
        float left = float.MaxValue,
            right = left,
            top = left,
            bottom = left;
        foreach (var part in board.Content())
        {
            part.GetWorldCorners(edgeCorners);
            foreach (var corner in edgeCorners)
            {
                Vector2 at = plate.InverseTransformPoint(corner);
                left = Mathf.Min(left, at.x - box.xMin);
                right = Mathf.Min(right, box.xMax - at.x);
                top = Mathf.Min(top, box.yMax - at.y);
                bottom = Mathf.Min(bottom, at.y - box.yMin);
                if (!Inside(outline, at))
                    fails.Add($"{when}: {part.name} runs out of the board");
            }
        }
        float least = Mathf.Min(Mathf.Min(left, right), Mathf.Min(top, bottom)),
            most = Mathf.Max(Mathf.Max(left, right), Mathf.Max(top, bottom));
        string margins = F(
            $"{when}: margins {left:0.0} left, {right:0.0} right, {top:0.0} top, {bottom:0.0} bottom"
        );
        notes.Add(margins);
        if (most - least > 4f)
            fails.Add(margins);
        TextsCut(plate, when, fails);
    }

    /// <summary>Inside a counter-clockwise outline that goes once around its middle.</summary>
    static bool Inside(List<Vector2> outline, Vector2 at)
    {
        bool inside = false;
        for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
        {
            var a = outline[i];
            var b = outline[j];
            if (a.y > at.y != b.y > at.y && at.x < (b.x - a.x) * (at.y - a.y) / (b.y - a.y) + a.x)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>Behind the board no text shows, which would read mirrored; before it all of them do again.</summary>
    IEnumerator BoardFromBehind(LessonBoard board, LessonId lesson, List<string> fails)
    {
        var middle = CentreOf(board.Plate.transform);
        var stand = OnIsland(TrainingIsland.Stand(lesson));
        int Shown() =>
            board
                .Plate.GetComponentsInChildren<Graphic>()
                .Count(g => g is not CutPlate && g.canvasRenderer.GetAlpha() > 0f);
        int before = Shown();
        yield return WarpTo(middle + Flat(middle - stand) * 1.5f);
        yield return TurnToward(middle, "behind the board");
        if (Shown() != 0)
            fails.Add($"{Shown()} of {before} parts of the board show from behind it");
        yield return ShotAt("vr-701-behind", middle);
        yield return WarpTo(stand);
        yield return TurnToward(middle, "at the board");
        if (Shown() != before)
            fails.Add($"{Shown()} of {before} parts of the board show from the front again");
    }

    /// <summary>The lesson again with <c>UI.TextScale</c> at its largest.</summary>
    IEnumerator LargeBoard(TrainingRun run, LessonId lesson, List<string> fails, List<string> notes)
    {
        float scaleWas = run.Board.Scale;
        float skipWas = run.Board.Skip.Position.y,
            crossWas = run.Board.Cross.Position.y;
        UIWorldFeature.Settings.TextScale.Value = ReadableText.MaxTextScale;
        TrainingRun.Begin(lesson);
        yield return WaitFor(() => Running(lesson), 6f);
        if (!Running(lesson))
        {
            Fail("the lesson does not start again");
            yield break;
        }
        var board = run.Board;
        notes.Add(F($"board x{board.Scale:0.00} at the largest text, x{scaleWas:0.00} before"));
        if (Mathf.Abs(board.Scale / scaleWas - ReadableText.MaxTextScale) > 0.02f)
            fails.Add("the largest text does not double the board");
        if (
            Mathf.Abs(board.Skip.Position.y - skipWas) > 0.01f
            || Mathf.Abs(board.Cross.Position.y - crossWas) > 0.01f
        )
            fails.Add("the orbs moved up or down with the text's size");
        board.Words[0].rectTransform.GetWorldCorners(edgeCorners);
        var end = edgeCorners[2];
        board.Words[1].rectTransform.GetWorldCorners(edgeCorners);
        float between = Vector3.Dot(edgeCorners[0] - end, board.Plate.transform.right);
        if (between <= 0f)
            fails.Add(F($"the plates under the orbs overlap by {-between:0.00} m"));
        JudgeBoard(board, "largest text", fails, notes);
        // The lesson runs from the landing on, the warp's fade a little longer.
        yield return WaitFor(() => ViewClear, 3f);
        yield return ShotAt("vr-701-large", CentreOf(board.Plate.transform));
        yield return PressBoardOrb(
            board.Cross,
            TrainingIsland.Board(lesson),
            () => run.Flow.Phase == LessonPhase.None,
            fails
        );
        if (run.Flow.Phase != LessonPhase.None)
            fails.Add("a hand in the large board's cross orb does not end the lesson");
    }

    // ---------------------------------------------------------------- vr.702

    /// <summary>
    /// vr.702: Hands and items from its row in Help, played twice in a row by scripted hands, once with the left and once
    /// with the right: an apple off the table, set down, off the sand, thrown, one on the belt, one in the pack. Each step is
    /// done only by its own action (<see cref="PlayLesson"/>), which in the second pass the belt and the pack would not be if
    /// they judged what is there and not what changed. The first pass ends with the pack in hand; the signpost then starts
    /// the lesson again, with the player emptied and a new pack and new apples at the station. Nothing may throw.
    /// </summary>
    IEnumerator HandsLessonStep()
    {
        const LessonId lesson = LessonId.Hands;
        var fails = new List<string>();
        var notes = new List<string>();
        NoteOffer();
        var drop = InteractConfig.Instance.ReleaseToDropEntry;
        if (drop != null)
        {
            setupSaved.Add((drop, drop.GetSerializedValue()));
            drop.Value = true;
        }
        if (
            !InventoryConfig.Instance.HolsterOnRelease
            || !InventoryConfig.Instance.BackpackOverShoulder
            || !PackHold.PanelOn
        )
        {
            stepSkip = "HolsterOnRelease, BackpackOverShoulder or PackPanel off";
            yield break;
        }
        yield return EnterIsland(lesson);
        if (!stepOk)
            yield break;
        WatchLog(true);
        yield return Until(
            () => Running(lesson),
            3f,
            "the lesson's row at the title does not start it on arrival"
        );
        if (!stepOk)
            yield break;
        var run = TrainingRun.Current;
        yield return ShotAt("vr-702-station", CentreOf(run.Board.Plate.transform), 3f);

        foreach (bool left in new[] { true, false })
        {
            string pass = left ? "first pass" : "second pass";
            if (!left)
            {
                SnapshotItems();
                yield return TakeAtPost(lesson, "after the tips, hands full");
                if (!stepOk)
                    yield break;
                yield return HandsRelease();
            }
            JudgeStation(pass, fresh: !left, fails);
            int slot = -1;
            yield return PlayLesson(
                run,
                (id, time, _) => DoHandsStep(id, time, left, () => slot, found => slot = found)
            );
            if (!stepOk)
            {
                failNote = $"{pass}, {Side(left)} hand: {failNote}";
                yield break;
            }
            if (run.Flow.Completed != 6 || !run.Board.TipsShown)
                fails.Add($"{pass}: {run.Flow.Completed} of 6 done, tips {run.Board.TipsShown}");
            if (left && !Carrier.Active)
                fails.Add("set-up: the first pass does not end with the pack in hand");
            notes.Add($"{pass}: {run.Flow.Completed} steps with the {Side(left)} hand");
        }
        run.EndLesson();
        yield return Wait(0.5f);
        if (CarriedNow() is { } kept)
            fails.Add("after the lesson the player still has " + kept);
        if (exceptionsSeen > 0)
            fails.Add($"{exceptionsSeen} exceptions during the lesson");
        Conclude(fails, notes);
    }

    /// <summary>A lesson that just began: the player has nothing, and one pack and two apples lie at the station, none of them
    /// from the last pass (<see cref="SnapshotItems"/>) when <paramref name="fresh"/>.</summary>
    void JudgeStation(string when, bool fresh, List<string> fails)
    {
        if (CarriedNow() is { } had)
            fails.Add($"{when} begins with {had}");
        int packs = 0,
            apples = 0,
            old = 0;
        foreach (var item in Item.ALL_ITEMS)
        {
            if (!LiesHere(item))
                continue;
            if (item.name.StartsWith(LessonHands.PackName, StringComparison.Ordinal))
                packs++;
            else if (item.name.StartsWith(LessonHands.AppleName, StringComparison.Ordinal))
                apples++;
            if (fresh && itemsBefore.Contains(item.GetInstanceID()))
                old++;
        }
        if (packs != 1 || apples != 2 || old > 0)
            fails.Add($"{when} begins with {packs} packs and {apples} apples, {old} left over");
    }

    /// <summary>Loose on the island, not in the hall under it.</summary>
    static bool LiesHere(Item item) =>
        item != null
        && item.itemState == ItemState.Ground
        && Vector3.Distance(item.Center(), IslandBuild.World(0f, 0f)) < TrainingIsland.ShoreRadius;

    /// <summary>What the player has in the hand, the slots and on the back; null with nothing.</summary>
    static string CarriedNow()
    {
        var has = new List<string>();
        if (HeldItem() is { } held && held != null)
            has.Add(held.name + " in hand");
        foreach (byte id in new byte[] { 0, 1, 2, 3, 250 })
            if (Character.localCharacter.player.GetItemSlot(id) is { } slot && !slot.IsEmpty())
                has.Add($"{slot.GetPrefabName()} in slot {id}");
        return has.Count > 0 ? string.Join(", ", has) : null;
    }

    /// <summary>What a player does for a step of Hands and items with the <paramref name="left"/> hand; the pack goes to the
    /// other one. The belt step tells the pack step its body slot.</summary>
    IEnumerator DoHandsStep(string step, int time, bool left, Func<int> slot, Action<int> stowedAt)
    {
        var c = Character.localCharacter;
        var campfire = IslandBuild.World(0f, 0f);
        switch (step)
        {
            case "grab":
                // As the game leaves an item whose script it switched off before its first frame (see
                // PhysicalInteraction.SameInstance): opening the hand must drop it all the same.
                foreach (var item in Item.ALL_ITEMS)
                    if (LiesHere(item))
                        item.data = null;
                yield return TakeApple(left, onSand: false);
                break;
            case "set-down":
                // Away from the table, so it lands on the sand.
                yield return TurnToward(campfire, "to set it down");
                yield return MoveTo(left, () => ChestFront(), 0.4f);
                yield return Wait(0.3f);
                string hold =
                    $"grip {PhysicalInteraction.HandAction(left)}, lets go of it {PhysicalInteraction.GripHolds(left)}, taken by {PhysicalInteraction.HeldReleaseTaker(left, out _)?.GetType().Name ?? "nothing"}, item in the left hand {LocalHold.ItemInLeftHand}, ReleaseToDrop {InteractConfig.Instance.ReleaseToDrop}, {StanceNote()}";
                yield return GripTo(left, 0f, 0.4f);
                yield return Until(
                    () => HeldItem() == null,
                    2f,
                    $"the open hand keeps the apple ({hold}; cue {UI.Affordances.Affordance.LastReason})"
                );
                break;
            case "from-sand":
                yield return TakeApple(left, onSand: true);
                break;
            case "throw":
                if (time > 0)
                    yield return TakeApple(left, onSand: false);
                if (!stepOk)
                    yield break;
                yield return TurnToward(campfire, "to throw");
                if (!left)
                {
                    // Second pass: the drop button, the only throw with ThrowByHand off.
                    yield return MoveTo(left, () => ChestFront(), 0.4f);
                    bool dropHand = VRInput.LeftHanded;
                    Script(dropHand).Secondary = true;
                    yield return WaitFor(() => c.refs.items.throwChargeLevel >= 0.6f, 2.5f);
                    Script(dropHand).Secondary = false;
                    yield return Until(
                        () => HeldItem() == null,
                        2f,
                        "the charged drop button keeps the apple"
                    );
                    break;
                }
                ThrowArc(left, out var windup, out var release);
                yield return MoveTrack(left, windup, 0.4f);
                yield return Wait(0.3f);
                yield return SwingRelease(left, windup, release);
                yield return Until(() => HeldItem() == null, 2f, "the swing keeps the apple");
                break;
            case "belt":
                yield return TakeApple(left, onSand: false);
                if (!stepOk)
                    yield break;
                var inv = BodyInventory.Instance;
                var selected = c.refs.items.currentSelectedSlot;
                int at = -1;
                for (int i = 0; inv.Valid && selected.IsSome && i < inv.Count; i++)
                    if (inv.Slot(i).GameSlot == selected.Value)
                        at = i;
                if (at < 0)
                {
                    Fail("set-up: no belt slot for the apple in hand");
                    yield break;
                }
                stowedAt(at);
                yield return OpenAtPosition(left, at, "the belt");
                if (stepOk)
                    yield return Until(() => HeldItem() == null, 2f, "the apple is not put away");
                break;
            case "backpack":
                yield return PackAnApple(left, slot());
                break;
        }
    }

    /// <summary>To the nearest apple, off the sand or off the table, and it into the hand.</summary>
    IEnumerator TakeApple(bool left, bool onSand)
    {
        var c = Character.localCharacter;
        Item apple = null;
        foreach (var item in Item.ALL_ITEMS)
            if (
                LiesHere(item)
                && item.name.StartsWith(LessonHands.AppleName, StringComparison.Ordinal)
                && LessonStation.OnSand(item) == onSand
                && (
                    apple == null
                    || FlatDistance(item.Center(), c.Center)
                        < FlatDistance(apple.Center(), c.Center)
                )
            )
                apple = item;
        if (apple == null)
        {
            Fail($"no apple on the {(onSand ? "sand" : "table")}");
            yield break;
        }
        // From the standing spot's side, which the table leaves free.
        yield return TakeLying(left, apple, OnIsland(TrainingIsland.Stand(LessonId.Hands)));
    }

    /// <summary>On the item's <paramref name="side"/>, facing it, the head at most a hand's width over <paramref name="back"/> metres off:
    /// an apple rolls on over the sand, and the body does not always settle where the warp put it. A step after it then, as
    /// a player takes.</summary>
    IEnumerator StandBefore(Item item, Vector3 side, float back)
    {
        float step = back;
        for (int tries = 0; tries < 4; tries++)
        {
            yield return WarpTo(item.Center() + side * step);
            yield return TurnToward(item.Center(), "at the item");
            float over = FlatDistance(VRRig.Instance.Head.position, item.Center()) - back;
            // Nor on top of it.
            if (over < 0.1f && over > 0.25f - back)
                break;
            Plugin.Log.LogInfo(F($"[selftest] {over:0.00} m too far off {item.name}: a step"));
            step -= over;
        }
    }

    /// <summary><paramref name="back"/> metres from the item, on the side of <paramref name="stand"/>, and it into the <paramref name="left"/>
    /// hand.</summary>
    IEnumerator TakeLying(bool left, Item item, Vector3 stand, float back = 0.7f)
    {
        var last = item.Center();
        yield return StandBefore(item, Flat(stand - last), back);
        yield return OpenFirst(left);
        // Bending in over it too: a suitcase keeps the body off what lies in it.
        yield return Sampled(
            ReachDown(
                left,
                () =>
                    item != null && item.itemState == ItemState.Ground
                        ? last = item.Center()
                        : last,
                0.6f
            ),
            () => LeanToFollow(left)
        );
        if (OverReach(left) is { } far)
        {
            Fail(far);
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        yield return Until(
            () => HeldItem() != null,
            3f,
            "the grip does not take the item: " + PhysicalInteraction.LastGripNote
        );
        if (stepOk)
            yield return StandUp(left);
    }

    /// <summary>The pack off the ground and on, the apple off the belt into <paramref name="left"/>, the other hand's grip over
    /// the shoulder, and the apple into a pocket. The pack stays in that hand.</summary>
    IEnumerator PackAnApple(bool left, int slot)
    {
        var c = Character.localCharacter;
        const int carried = Inventory.PackPanel.CarriedPanel;
        Item pack = null;
        foreach (var item in Item.ALL_ITEMS)
            if (item is Backpack && LiesHere(item))
                pack = item;
        if (pack == null)
        {
            Fail("no pack at the station");
            yield break;
        }
        // From the shore, past the table.
        yield return StandBefore(pack, Flat(pack.Center() - IslandBuild.World(0f, 0f)), 0.75f);
        yield return ShoulderWearFrom(!left, pack);
        if (!stepOk)
            yield break;
        yield return StandUp(!left);
        if (TrainingRun.Current.Flow.Phase != LessonPhase.Step)
        {
            Fail("an empty pack on the back completes it");
            yield break;
        }
        yield return MoveTo(
            left,
            () => VRRig.Instance.Origin.TransformPoint(BodyInventory.Instance.Anchor(slot)),
            0.5f
        );
        yield return GripAtSlot(left, slot);
        yield return UntilPack(
            () => HeldItem() != null && HeldItem() is not Backpack,
            2f,
            "the grip at the belt does not draw the apple"
        );
        if (!stepOk)
            yield break;
        yield return StandUp(left);
        yield return ShoulderGrip(!left);
        if (!stepOk)
            yield break;
        yield return MoveTo(!left, () => HandFront(!left), 0.5f);
        int row = EmptyPocket(WornData(c), Panels.Panel(carried).Pockets);
        if (row < 0)
        {
            Fail("the new pack has no empty pocket: " + PackNote());
            yield break;
        }
        yield return AimRow(left, carried, row, RowAct.Put);
        if (!stepOk)
            yield break;
        yield return ReleaseOnRow(left, carried, row);
        yield return UntilPack(
            () => HeldItem() == null || HeldItem() is Backpack,
            2f,
            "the apple stays in hand over the empty pocket"
        );
    }

    // ---------------------------------------------------------------- vr.703

    /// <summary>How far over the ground the rope's end hangs: in reach of a standing player, and off the sand.</summary>
    const float RopeEndLow = 0.4f;
    const float RopeEndHigh = 1.4f;

    /// <summary>As high as a standing player's hand comes, over the ground.</summary>
    const float RopeReach = 2.2f;

    /// <summary>
    /// vr.703: Climbing from its row in Help. The rope hangs down the rock, spooled out and off the sand, 7 s after the
    /// start. Scripted hands climb the rock, climb the rope, set a piton and hang from it, each step done only by its own
    /// action (<see cref="PlayLesson"/>). Then the lesson again with every step before the last skipped: a set piton is
    /// there. After each end no handle and no rope is left.
    /// </summary>
    IEnumerator ClimbingLessonStep()
    {
        const LessonId lesson = LessonId.Climbing;
        var fails = new List<string>();
        var notes = new List<string>();
        if (!ClimbHands.RopeHands || !ClimbHands.HandleHands)
        {
            stepSkip = "RopeHandOverHand or PitonGripHang off";
            yield break;
        }
        NoteOffer();
        yield return EnterIsland(lesson);
        if (!stepOk)
            yield break;
        WatchLog(true);
        yield return Until(
            () => Running(lesson),
            3f,
            "the lesson's row at the title does not start it on arrival"
        );
        if (!stepOk)
            yield break;
        var run = TrainingRun.Current;
        yield return Wait(7f);
        testRope = AtCliff<RopeAnchorWithRope>().Select(anchor => anchor.rope).FirstOrDefault();
        if (testRope != null)
            yield return RopeStill();
        JudgeRope(fails, notes);
        Plugin.Log.LogInfo("[selftest] vr.703: " + string.Join("; ", notes));
        var beside =
            (
                CentreOf(run.Board.Plate.transform)
                + IslandBuild.OnCliff(TrainingIsland.CliffFace - 1f, LessonClimbing.RopeSide)
                + Vector3.up * 1.5f
            ) / 2f;
        yield return ShotAt("vr-703-station", beside, 4f);

        yield return PlayLesson(run, DoClimbingStep, _ => OffTheCliff());
        if (!stepOk)
            yield break;
        if (run.Flow.Completed != 5 || !run.Board.TipsShown)
            fails.Add($"{run.Flow.Completed} of 5 steps done, tips {run.Board.TipsShown}");
        run.EndLesson();
        yield return Wait(0.5f);
        NothingAtCliff("after the lesson", fails);

        if (!TrainingRun.Begin(lesson))
            fails.Add("the lesson does not start again");
        yield return WaitFor(() => Running(lesson), 6f);
        for (int i = 0; i < 4; i++)
        {
            run.Flow.Skip();
            yield return Frames(2);
        }
        int pitons = AtCliff<ClimbHandle>().Count;
        if (run.Flow.Step?.Id != "hang" || pitons != 1)
            fails.Add($"{pitons} pitons in the rock at step {run.Flow.Step?.Id}, piton skipped");
        run.EndLesson();
        yield return Wait(0.5f);
        NothingAtCliff("after the skipped one", fails);
        if (exceptionsSeen > 0)
            fails.Add($"{exceptionsSeen} exceptions during the lesson");
        Conclude(fails, notes);
    }

    /// <summary>On the island; the airport's own climbing wall has a rope too.</summary>
    static List<T> AtCliff<T>()
        where T : Component =>
        FindObjectsByType<T>(FindObjectsSortMode.None)
            .Where(thing =>
                Vector3.Distance(thing.transform.position, IslandBuild.World(0f, 0f))
                < TrainingIsland.EdgeRadius
            )
            .ToList();

    static void NothingAtCliff(string when, List<string> fails)
    {
        int handles = AtCliff<ClimbHandle>().Count,
            anchors = AtCliff<RopeAnchorWithRope>().Count,
            ropes = AtCliff<Rope>().Count;
        if (handles + anchors + ropes > 0)
            fails.Add($"{when}: {handles} pitons, {anchors} rope anchors, {ropes} ropes left");
    }

    /// <summary>The cliff's one rope, spooled out: its end between <see cref="RopeEndLow"/> and <see cref="RopeEndHigh"/>
    /// over the ground, and every segment before the rock and within 1 m of it. Leaves <see cref="testRope"/>.</summary>
    void JudgeRope(List<string> fails, List<string> notes)
    {
        var anchors = AtCliff<RopeAnchorWithRope>();
        testRope = anchors.Count == 1 ? anchors[0].rope : null;
        if (testRope == null)
        {
            fails.Add($"{anchors.Count} rope anchors at the cliff, or no rope on it");
            return;
        }
        float end = float.MaxValue,
            lowest = float.MaxValue,
            nearest = float.MaxValue,
            farthest = float.MinValue;
        // From this far before a segment, so one inside the rock is seen too.
        const float before = 2f;
        var outward = LessonClimbing.Outward;
        foreach (var segment in testRope.GetRopeSegments())
        {
            var at = segment.position;
            float ground = IslandBuild
                .World(at.x - TrainingIsland.Centre.X, at.z - TrainingIsland.Centre.Z)
                .y;
            end = Mathf.Min(end, at.y - ground);
            lowest = Mathf.Min(lowest, at.y);
            float gap = Terrain(at - outward * before, outward, before + 5f, out var rock)
                ? rock.distance - before
                : float.MaxValue;
            nearest = Mathf.Min(nearest, gap);
            farthest = Mathf.Max(farthest, gap);
        }
        // Hanging still, every segment a standing player reaches for can be taken (RopeSegment.IsInteractible,
        // RopeSegment.cs:49-56), but for the lowest, whose slant is left over from the spooling (LessonClimbing.RopeClear).
        int flat = testRope
            .GetRopeSegments()
            .Count(segment =>
                segment.position.y > lowest
                && segment.position.y - lowest + end < RopeReach
                && !segment.GetComponent<RopeSegment>().IsInteractible(Character.localCharacter)
            );
        var slants = testRope
            .GetRopeSegments()
            .Select(segment =>
                (
                    Up: segment.position.y - lowest + end,
                    Slant: Vector3.Angle(segment.up, Vector3.up),
                    Out: Vector3.Dot(segment.position - anchors[0].transform.position, outward),
                    Side: Vector3.Dot(
                        segment.position - anchors[0].transform.position,
                        Vector3.Cross(Vector3.up, outward)
                    ),
                    Lean: Vector3.Dot(segment.up, outward),
                    LeanSide: Vector3.Dot(segment.up, Vector3.Cross(Vector3.up, outward)),
                    Speed: segment.GetComponent<Rigidbody>().linearVelocity.magnitude
                )
            )
            .ToList();
        Plugin.Log.LogInfo(
            "[selftest] vr.703 rope, height, slant, out, side, lean out, lean side, m/s: "
                + string.Join(
                    ", ",
                    slants.Select(at =>
                        F(
                            $"[{at.Up:0.00} {at.Slant:0} {at.Out:0.00} {at.Side:0.00} {at.Lean:0.00} {at.LeanSide:0.00} {at.Speed:0.00}]"
                        )
                    )
                )
        );

        string note = F(
            $"rope of {testRope.SegmentCount} segments: end {end:0.00} m over the ground, {nearest:0.00} to {farthest:0.00} m before the rock, {flat} in reach too flat to take"
        );
        notes.Add(note);
        if (end is < RopeEndLow or > RopeEndHigh || nearest < -0.1f || farthest > 1f || flat > 0)
            fails.Add(note);
    }

    /// <summary>What a player does for a step of Climbing, until <paramref name="done"/>.</summary>
    IEnumerator DoClimbingStep(string step, int time, Func<bool> done)
    {
        bool left = VRInput.LeftHanded;
        switch (step)
        {
            case "rock":
                yield return StandAtRock(0.55f);
                if (stepOk)
                    yield return ClimbRock(left, done);
                break;
            case "rope":
                yield return StandAtRope();
                if (stepOk)
                    yield return ClimbTestRope(left, done);
                break;
            case "rope-to-rock":
                yield return StandAtRope();
                if (stepOk && time == 1)
                {
                    // A miss first: off the rope and on the sand. It takes nothing off the count.
                    yield return GrabRope(left);
                    if (stepOk)
                        yield return PullDown(left, 0.3f, 0.6f);
                    yield return OffTheCliff();
                    yield return Wait(1f);
                    if (stepOk && done())
                        Fail("a miss changes the count");
                    if (stepOk)
                        yield return StandAtRope();
                }
                if (stepOk)
                    yield return RopeToRock(time % 2 == 0 ? left : !left, ledge: time == 2, done);
                break;
            case "piton":
                yield return SetPiton(left, done);
                break;
            case "hang":
                testHandle = AtCliff<ClimbHandle>().FirstOrDefault();
                if (testHandle == null)
                {
                    Fail("no piton to hang from");
                    yield break;
                }
                var handle = testHandle.transform.position;
                yield return WarpTo(handle - LessonClimbing.Outward * 0.5f);
                yield return TurnToward(handle, "at the piton");
                yield return HangOnHandle(left);
                if (stepOk)
                    yield return WaitFor(done, 2f);
                break;
        }
        // A step done more than once holds on, for PlayLesson to see that this does not count again.
        if (stepOk && step is not ("rope-to-rock" or "hang"))
            yield return OffTheCliff();
    }

    /// <summary>Down again at the cliff: <see cref="LetGoAll"/> goes back to the airport's spawn. The hands open first: a
    /// closed one on its way to rest climbs.</summary>
    IEnumerator OffTheCliff()
    {
        var c = Character.localCharacter;
        Script(true).Grip = Script(false).Grip = 0f;
        yield return Wait(0.5f);
        if (c.data.isClimbingAnything || c.data.currentClimbHandle != null)
            c.refs.climbing.StopAnyClimbing();
        yield return HandsRelease();
        yield return WaitFor(() => c.data.isGrounded, 3f);
    }

    /// <summary>Before the middle of the rock, <paramref name="back"/> metres off its face and turned to it.</summary>
    IEnumerator StandAtRock(float back)
    {
        var outward = LessonClimbing.Outward;
        var from = OnIsland(TrainingIsland.Stand(LessonId.Climbing)) + Vector3.up * 1.4f;
        if (!Terrain(from, outward, 5f, out var rock))
        {
            Fail("no rock before the climbing station");
            yield break;
        }
        yield return WarpTo(rock.point - outward * back);
        yield return TurnToward(rock.point, "at the rock");
    }

    /// <summary>Hand over hand up the rock, each hand from a hold at eye height, until <paramref name="done"/>.</summary>
    IEnumerator ClimbRock(bool first, Func<bool> done)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var outward = LessonClimbing.Outward;
        var right = Vector3.Cross(Vector3.up, outward);
        for (int i = 0; i < 10 && !done(); i++)
        {
            bool hand = i % 2 == 0 ? first : !first;
            var from = rig.Head.position + Vector3.down * 0.1f + right * (hand ? -0.15f : 0.15f);
            if (!Terrain(from, outward, 1.2f, out var high))
            {
                Fail($"no hold for pull {i + 1}");
                yield break;
            }
            var hold = high.point + high.normal * 0.04f;
            yield return MoveTo(hand, () => hold, 0.4f);
            if (OverReach(hand) is { } far)
            {
                Fail(far);
                yield break;
            }
            yield return GripTo(hand, 1f, 0.1f);
            yield return Until(
                () => c.data.isClimbing,
                2f,
                $"pull {i + 1} does not hold the rock: {PhysicalInteraction.LastGripNote}"
            );
            if (!stepOk)
                yield break;
            yield return GripTo(!hand, 0f, 0.1f);
            yield return PullDown(hand, 0.4f, 0.6f);
            yield return Wait(0.3f);
        }
    }

    IEnumerator StandAtRope()
    {
        if (testRope == null)
        {
            Fail("no rope to climb");
            yield break;
        }
        var hold = NearestRopeSegment(VRRig.Instance.Head.position, out _).position;
        yield return WarpTo(hold - LessonClimbing.Outward * 0.5f);
        yield return TurnToward(hold, "at the rope");
        yield return RopeStill();
    }

    /// <summary>On the rope with the <paramref name="hold"/> hand and up it, off the ground; the other hand closes on the rock beside
    /// it, which completes nothing yet; then the first lets the rope go.</summary>
    IEnumerator RopeToRock(bool hold, bool ledge, Func<bool> done)
    {
        var c = Character.localCharacter;
        yield return GrabRope(hold);
        if (!stepOk)
            yield break;
        yield return PullDown(hold, 0.3f, 0.6f);
        yield return Wait(0.8f);
        // The grab sets the rope swinging, which carries the player past a hand's reach of the rock and back.
        float still = Now;
        yield return WaitFor(
            () =>
            {
                if (
                    c.data.avarageVelocity.magnitude > 0.15f
                    || !Terrain(VRRig.Instance.Head.position, LessonClimbing.Outward, 0.85f, out _)
                )
                    still = Now;
                return Now > still + 0.7f;
            },
            12f
        );
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.703: hangs still {Now - still:0.0} s, {c.data.avarageVelocity.magnitude:0.00} m/s"
            )
        );
        yield return TakeRockFromLine(!hold, LessonClimbing.Outward);
        if (!stepOk)
            yield break;
        if (done() || !c.data.isRopeClimbing || c.data.isGrounded)
        {
            Fail(
                $"with the rope still held: done {done()}, on the rope {c.data.isRopeClimbing}, grounded {c.data.isGrounded}"
            );
            yield break;
        }
        GameObject step = null;
        if (ledge)
        {
            // Ground right under the feet, so they touch down before the 0.2 s to the take are over.
            float foot = Mathf.Min(
                HostPart(c, BodypartType.Foot_L).y,
                HostPart(c, BodypartType.Foot_R).y
            );
            step = GameObject.CreatePrimitive(PrimitiveType.Cube);
            spawned.Add(step);
            step.name = "PeakXR_TestLedge";
            step.layer = LayerMask.NameToLayer("Map");
            step.transform.position = new Vector3(c.Center.x, foot - 0.25f, c.Center.z);
            step.transform.localScale = new Vector3(0.8f, 0.2f, 0.8f);
            Physics.SyncTransforms();
        }
        yield return GripTo(hold, 0f, 0.1f);
        bool touched = false;
        yield return Until(
            () =>
            {
                touched |= !c.data.isRopeClimbing && c.data.isGrounded;
                return c.data.isClimbing;
            },
            1f,
            "the hand on the rock does not take it as the rope is let go: "
                + PhysicalInteraction.LastGripNote
        );
        Plugin.Log.LogInfo($"[selftest] vr.703: ledge {ledge}, on it before the rock {touched}");
        if (stepOk && ledge && !touched)
            Fail("set-up: the feet do not touch down before the hand takes the rock");
        if (step != null)
            Destroy(step);
    }

    /// <summary>Hand over hand up <see cref="testRope"/> until <paramref name="done"/>.</summary>
    IEnumerator ClimbTestRope(bool first, Func<bool> done)
    {
        var c = Character.localCharacter;
        yield return GrabRope(first);
        for (int i = 0; stepOk && i < 8 && !done(); i++)
        {
            bool hand = i % 2 == 0 ? first : !first;
            if (i > 0)
            {
                var next = NearestRopeSegment(VRRig.Instance.Head.position, out _);
                yield return MoveTo(hand, () => next.position, 0.4f);
                yield return GripTo(hand, 1f, 0.1f);
                yield return GripTo(!hand, 0f, 0.1f);
            }
            yield return PullDown(hand, 0.4f, 0.6f);
            yield return Wait(0.3f);
            if (!done() && !c.data.isRopeClimbing)
                Fail($"off the rope after pull {i + 1}: {PhysicalInteraction.LastGripNote}");
        }
    }

    /// <summary>The piton off the sand, its blade at the rock, and the trigger held until <paramref name="done"/>.</summary>
    IEnumerator SetPiton(bool left, Func<bool> done)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var lying = Item.ALL_ITEMS.FirstOrDefault(item =>
            LiesHere(item)
            && item.name.StartsWith(LessonClimbing.SpikeName, StringComparison.Ordinal)
        );
        if (lying == null)
        {
            Fail("no piton at the station");
            yield break;
        }
        yield return TakeLying(left, lying, OnIsland(TrainingIsland.Stand(LessonId.Climbing)));
        if (!stepOk)
            yield break;
        // Room for the blade, which reaches 0.7 m past the hand.
        yield return StandAtRock(1.1f);
        if (!stepOk)
            yield break;
        yield return WaitFor(() => c.data.sinceItemAttach > 0.6f, 1f);
        var outward = LessonClimbing.Outward;
        var chest = rig.Head.position + Vector3.down * 0.15f;
        if (!Terrain(chest, outward, 3f, out var rock))
        {
            Fail("no rock before the piton");
            yield break;
        }
        SetHand(left, rig.Origin.InverseTransformPoint(chest + outward * 0.3f));
        for (float until = Now + 0.8f; Now < until; )
        {
            AimHeldAt(rig, left, rock.point);
            yield return null;
        }
        Script(left).Trigger = 1f;
        var held = HeldItem();
        yield return WaitFor(done, (held != null ? held.usingTimePrimary : 0f) + 2f);
        Script(left).Trigger = 0f;
    }

    // ---------------------------------------------------------------- vr.704

    /// <summary>
    /// vr.704: Camp from its row in Help. A closed suitcase and an unlit fire stand there. Scripted hands lift the lid, light
    /// the fire with the torch, cook the marshmallow, eat it and press the bandage on, each step done only by its own action
    /// (<see cref="PlayLesson"/>). Hunger is staged beside the lit fire, where the game refuses to add any; an injury past the
    /// safety limit is cleared and the staged one comes back without completing the bandage step. No light asks the game to
    /// save. Then the lesson again with the suitcase and the fire skipped: the fire burns and a marshmallow lies there. After
    /// each end nothing of it is left.
    /// </summary>
    IEnumerator CampLessonStep()
    {
        const LessonId lesson = LessonId.Camp;
        var fails = new List<string>();
        var notes = new List<string>();
        if (
            !Setting("Interaction", "LiftLidToOpen", true)
            || !Setting("Interaction", "LightWithFlame", true)
            || !Setting("Interaction", "CookOverFire", true)
            || !Setting("Interaction", "PressToBody", true)
            || !InteractConfig.Instance.EatAtMouth
        )
        {
            stepSkip = "LiftLidToOpen, LightWithFlame, CookOverFire, PressToBody or EatAtMouth off";
            yield break;
        }
        NoteOffer();
        var drop = InteractConfig.Instance.ReleaseToDropEntry;
        if (drop != null)
        {
            setupSaved.Add((drop, drop.GetSerializedValue()));
            drop.Value = true;
        }
        yield return EnterIsland(lesson);
        if (!stepOk)
            yield break;
        // It locks and clears the statuses this lesson is about; the runner turns it on again after the step.
        SandboxActions.SetGodMode(false);
        WatchLog(true);
        yield return Until(
            () => Running(lesson),
            3f,
            "the lesson's row at the title does not start it on arrival"
        );
        if (!stepOk)
            yield break;
        var run = TrainingRun.Current;
        int saves = SelfTestProgressGuard.SaveCallsBlocked;
        CampSetOut("at the start", fails);

        yield return PlayLesson(run, (id, _, done) => DoCampStep(id, done, fails, notes));
        if (!stepOk)
            yield break;
        if (run.Flow.Completed != 5 || !run.Board.TipsShown)
            fails.Add($"{run.Flow.Completed} of 5 steps done, tips {run.Board.TipsShown}");
        run.EndLesson();
        yield return Wait(0.5f);
        NothingAtCamp("after the lesson", fails);

        if (!TrainingRun.Begin(lesson))
            fails.Add("the lesson does not start again");
        yield return WaitFor(() => Running(lesson), 6f);
        CampSetOut("the second time", fails);
        for (int i = 0; i < 2; i++)
        {
            run.Flow.Skip();
            yield return Frames(3);
        }
        bool lit = CampFire() is { } fire && fire.Lit;
        if (run.Flow.Step?.Id != "cook" || !lit || LyingHere(LessonCamp.MarshmallowName) == null)
            fails.Add(
                $"suitcase and fire skipped: step {run.Flow.Step?.Id}, fire lit {lit}, marshmallow {LyingHere(LessonCamp.MarshmallowName) != null}"
            );
        run.EndLesson();
        yield return Wait(0.5f);
        NothingAtCamp("after the skipped one", fails);
        saves = SelfTestProgressGuard.SaveCallsBlocked - saves;
        if (saves > 0)
            fails.Add($"the game was asked {saves} times to write or delete the quicksave");
        if (exceptionsSeen > 0)
            fails.Add($"{exceptionsSeen} exceptions during the lesson");
        Conclude(fails, notes);
    }

    static Item LyingHere(string name) =>
        Item.ALL_ITEMS.FirstOrDefault(item =>
            LiesHere(item) && item.name.StartsWith(name, StringComparison.Ordinal)
        );

    /// <summary>The Camp station's fire, not the one in the island's middle.</summary>
    static Campfire CampFire() =>
        AtCliff<Campfire>()
            .FirstOrDefault(fire =>
                FlatDistance(fire.transform.position, IslandBuild.World(0f, 0f)) > 5f
            );

    static void CampSetOut(string when, List<string> fails)
    {
        var cases = AtCliff<Luggage>();
        var fire = CampFire();
        if (cases.Count != 1 || cases[0].IsOpen || fire == null || fire.Lit)
            fails.Add(
                $"{when}: {cases.Count} suitcases, open {cases.Any(c => c.IsOpen)}, a fire {fire != null}, lit {fire != null && fire.Lit}"
            );
    }

    static void NothingAtCamp(string when, List<string> fails)
    {
        int cases = AtCliff<Luggage>().Count,
            items = Item.ALL_ITEMS.Count(LiesHere);
        bool fire = CampFire() != null;
        if (cases + items > 0 || fire || CarriedNow() != null)
            fails.Add(
                $"{when}: {cases} suitcases, {items} items, the fire {fire}, on the player {CarriedNow() ?? "nothing"} left"
            );
    }

    /// <summary>What a player does for a step of Camp, until <paramref name="done"/>.</summary>
    IEnumerator DoCampStep(string step, Func<bool> done, List<string> fails, List<string> notes)
    {
        bool left = VRInput.LeftHanded;
        var stand = OnIsland(TrainingIsland.Stand(LessonId.Camp));
        var afflictions = Character.localCharacter.refs.afflictions;
        switch (step)
        {
            case "suitcase":
                var lug = AtCliff<Luggage>()[0];
                yield return WarpTo(lug.Center() + Flat(stand - lug.Center()) * 0.8f);
                yield return TurnToward(lug.Center(), "at the suitcase");
                yield return LiftLid(lug);
                yield return HandsRelease();
                break;
            case "fire":
                yield return TakeFor(left, LessonCamp.TorchName, stand);
                if (stepOk)
                    yield return LightCampFire(left, done);
                if (!stepOk)
                    yield break;
                yield return HandsRelease();
                yield return Until(() => HeldItem() == null, 2f, "the open hand keeps the torch");
                break;
            case "cook":
                yield return TakeFor(left, LessonCamp.MarshmallowName, stand);
                if (stepOk)
                    yield return CookAtCamp(left, done, fails);
                break;
            case "eat":
                float hunger = afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Hunger);
                notes.Add(F($"hunger {hunger:0.00} as the eating step runs"));
                if (Mathf.Abs(hunger - LessonCamp.StagedHunger) > 0.03f)
                    fails.Add(F($"hunger is {hunger:0.00}, want {LessonCamp.StagedHunger:0.00}"));
                if (afflictions.canGetHungry)
                    fails.Add("set-up: the lit fire does not keep hunger off");
                if (HeldItem() == null)
                {
                    Fail("no marshmallow in hand to eat");
                    yield break;
                }
                // Also judges that the hunger falls.
                yield return EatHeld();
                yield return HandsRelease();
                break;
            case "bandage":
                yield return SafetyClear(done, fails);
                yield return TakeFor(left, LessonCamp.BandageName, stand);
                if (stepOk)
                    yield return BandageHeld(HeldItem(), false, "vr-704-bandage");
                yield return HandsRelease();
                break;
        }
    }

    IEnumerator TakeFor(bool left, string name, Vector3 stand, float back = 0.7f)
    {
        var item = LyingHere(name);
        if (item == null)
            Fail($"no {name} at the station");
        else
            yield return TakeLying(left, item, stand, back);
    }

    /// <summary>An injury that would soon knock the player out: cleared, the staged one is back, and that is no
    /// healing.</summary>
    static IEnumerator SafetyClear(Func<bool> done, List<string> fails)
    {
        const CharacterAfflictions.STATUSTYPE injury = CharacterAfflictions.STATUSTYPE.Injury;
        var afflictions = Character.localCharacter.refs.afflictions;
        float Off() => Mathf.Abs(afflictions.GetCurrentStatus(injury) - LessonCamp.StagedInjury);
        if (Off() > 0.03f)
            fails.Add(F($"the bandage step begins {Off():0.00} off its injury"));
        afflictions.SetStatus(injury, 0.7f);
        yield return Wait(0.5f);
        if (Off() > 0.03f)
            fails.Add(F($"an injury of 0.70 became {afflictions.GetCurrentStatus(injury):0.00}"));
        yield return Wait(1f);
        if (done())
            fails.Add("the safety clear completes the bandage step");
    }

    /// <summary>Before the station's fire, coming from the open ground between it, the suitcase and the table.</summary>
    IEnumerator StandAtCampFire(Vector3 fireBase)
    {
        var stand = OnIsland(TrainingIsland.Stand(LessonId.Camp));
        yield return WarpTo(stand + Flat(stand - IslandBuild.World(0f, 0f)) * 2.2f);
        yield return ApproachFire(fireBase);
    }

    /// <summary>The torch lit with its trigger and held in the wood until <paramref name="done"/>, as vr.26 does.</summary>
    IEnumerator LightCampFire(bool left, Func<bool> done)
    {
        var fire = CampFire();
        var fireBase = ItemGestures.FireBase(fire);
        yield return StandAtCampFire(fireBase);
        var torch = HeldItem();
        if (torch == null)
        {
            Fail("the torch left the hand on the way to the fire");
            yield break;
        }
        yield return GripForUse(left);
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => HandLights.IsLit(torch),
            GameTiming.Budget(GameTiming.UseSeconds(torch))
        );
        Script(left).Trigger = 0f;
        yield return Wait(0.3f);
        if (!HandLights.IsLit(torch))
        {
            Fail("the torch does not light on its trigger");
            yield break;
        }
        var flame = FireGestures.FlamePoint(torch);
        if (flame == null)
            flame = torch.transform;
        var goal =
            fireBase + Flat(Character.localCharacter.Center - fireBase) * 0.2f + Vector3.up * 0.2f;
        yield return StoopOver(goal, 0.6f);
        float hold = GameTiming.InteractSeconds(fire, Character.localCharacter);
        bool entered = false;
        BeginCarry();
        for (float end = Now + GameTiming.Budget(hold, 3f); Now < end && !done(); )
        {
            float zone = FireGestures.LightZoneDistance(fire, flame.position);
            entered |= zone <= 0f;
            if (!entered)
                CarryToward(left, flame.position, goal);
            else if (zone > 0f)
                SteerBack(left, flame.position, goal);
            HoldInReach(left);
            yield return null;
        }
        if (!done())
            Fail(
                $"the flame does not light the fire: in its zone {entered}, fire {fire.state}; {ReachNote()}"
            );
        else
            yield return StandUp(left);
    }

    /// <summary>The marshmallow over the fire until <paramref name="done"/>, as vr.25 does. The board's bar must move on
    /// meanwhile. A shot of the station with it.</summary>
    IEnumerator CookAtCamp(bool left, Func<bool> done, List<string> fails)
    {
        var run = TrainingRun.Current;
        var fire = CampFire();
        var fireBase = ItemGestures.FireBase(fire);
        float from = run.Board.Shown,
            most = from;
        // It cooks from the approach on, as soon as it is over the fire.
        void Watch()
        {
            if (!done())
                most = Mathf.Max(most, run.Board.Shown);
        }
        yield return Sampled(StandAtCampFire(fireBase), Watch);
        yield return ShotAt(
            "vr-704-station",
            (CentreOf(run.Board.Plate.transform) + fireBase) / 2f,
            3.5f
        );
        var food = HeldItem();
        if (food == null)
        {
            Fail("the marshmallow left the hand on the way to the fire");
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        var goal =
            fireBase
            + Flat(Character.localCharacter.Center - fireBase) * 0.35f
            + Vector3.up * 0.55f;
        yield return Sampled(StoopOver(goal, 0.6f), Watch);
        float cook = GameTiming.InteractSeconds(fire, Character.localCharacter);
        BeginCarry();
        for (float end = Now + GameTiming.Budget(cook, 3f); Now < end && !done() && food != null; )
        {
            CarryToward(left, food.Center(), goal);
            HoldInReach(left);
            yield return null;
            Watch();
        }
        if (!done())
        {
            Fail($"the marshmallow does not cook, fire lit {fire.Lit}; {ReachNote()}");
            yield break;
        }
        if (most < from + 0.05f)
            fails.Add(F($"the bar stays at {most:0.00} while the marshmallow cooks"));
        yield return StandUp(left);
    }

    // ---------------------------------------------------------------- vr.705

    /// <summary>
    /// vr.705: Team from its row in Help, with the artificial friend. The friend stands at the station as a scout of their
    /// own and the player stays the player. Scripted hands ping, play an emote, feed the friend, free them from the web with
    /// an open palm and carry them, each step done only by its own action (<see cref="PlayLesson"/>); then the friend gets
    /// up. After the lesson the friend is gone. Then the lesson again: a friend in the sea is replaced, a skipped carry
    /// wakes the friend, and the pause menu's quit with the friend there leaves nothing behind.
    /// </summary>
    IEnumerator TeamLessonStep()
    {
        const LessonId lesson = LessonId.Team;
        var fails = new List<string>();
        var notes = new List<string>();
        if (
            !SocialConfig.Instance.HandInteract
            || !SocialConfig.Instance.FeedAtMouth
            || !SocialConfig.Instance.ReachOut
        )
        {
            stepSkip = "HandInteract, FeedAtMouth or ReachOut off";
            yield break;
        }
        NoteOffer();
        yield return EnterIsland(lesson);
        if (!stepOk)
            yield break;
        // As in the dummy block, whose hand moves these are; the runner turns it on again after the step.
        SandboxActions.SetGodMode(false);
        WatchLog(true);
        yield return Until(
            () => Running(lesson),
            3f,
            "the lesson's row at the title does not start it on arrival"
        );
        if (!stepOk)
            yield break;
        var run = TrainingRun.Current;
        yield return FriendStands("at the start", fails);
        if (!stepOk)
            yield break;
        yield return ShotAt(
            "vr-705-station",
            (CentreOf(run.Board.Plate.transform) + DummyFriend.Body.Center) / 2f,
            3.5f
        );

        yield return PlayLesson(
            run,
            DoTeamStep,
            id => id == "web" ? LowerToRest(run.Flow.Times) : ReachOutPark()
        );
        if (!stepOk)
            yield break;
        if (run.Flow.Completed != 5 || !run.Board.TipsShown)
            fails.Add($"{run.Flow.Completed} of 5 steps done, tips {run.Board.TipsShown}");
        yield return FriendGetsUp("after the carry", fails);
        PlayerKept("after the lesson", fails);
        run.EndLesson();
        yield return FriendGone("after the lesson", fails);

        if (!TrainingRun.Begin(lesson))
            fails.Add("the lesson does not start again");
        yield return WaitFor(() => Running(lesson), 6f);
        yield return FriendStands("the second time", fails);
        if (!stepOk)
            yield break;
        var first = DummyFriend.Body;
        var sea = IslandBuild.World(0f, -30f);
        sea.y = TrainingIsland.Centre.Y - 0.6f;
        SandboxActions.Warp(first, sea);
        // The warp of a body the game has not registered starts 30 frames late (Character.cs:1920-1928).
        yield return WaitFor(() => DummyFriend.Active && DummyFriend.Body != first, 5f);
        if (!DummyFriend.Active || DummyFriend.Body == first)
            fails.Add("no new friend comes for one in the sea");
        yield return FriendStands("after the sea", fails);
        if (!stepOk)
            yield break;
        for (int i = 0; i < 4; i++)
        {
            run.Flow.Skip();
            yield return Frames(3);
        }
        if (run.Flow.Step?.Id != "carry" || !DummyFriend.Body.data.fullyPassedOut)
            fails.Add(
                $"four steps skipped: step {run.Flow.Step?.Id}, friend passed out {DummyFriend.Body.data.fullyPassedOut}"
            );
        run.Flow.Skip();
        yield return FriendGetsUp("after a skipped carry", fails);
        if (exceptionsSeen > 0)
            fails.Add($"{exceptionsSeen} exceptions during the lesson");
        WatchLog(false);
        yield return QuitByPauseMenu(fails, notes);
        if (!stepOk)
            yield break;
        if (DummyFriend.Active)
            fails.Add("the friend is still there at the title");
        Conclude(fails, notes);
    }

    /// <summary>The friend is up on the ground within 3 s, a scout of their own by the lesson's name, and the player is
    /// still the player.</summary>
    IEnumerator FriendStands(string when, List<string> fails)
    {
        var friend = DummyFriend.Body;
        if (friend == null)
        {
            Fail($"{when}: no friend at the station (see the [ui.guide] lines)");
            yield break;
        }
        yield return WaitFor(
            () => friend == null || (friend.data.isGrounded && !friend.data.passedOut),
            3f
        );
        if (friend == null)
        {
            Fail($"{when}: the friend vanished");
            yield break;
        }
        float off = FlatDistance(friend.Center, OnIsland(TrainingIsland.Stand(LessonId.Team)));
        if (!friend.data.isGrounded || friend.data.passedOut || off is < 1.5f or > 3.5f)
            fails.Add(
                F(
                    $"{when}: friend grounded {friend.data.isGrounded}, passed out {friend.data.passedOut}, {off:0.00} m from the standing spot"
                )
            );
        if (friend.IsLocal || friend.isBot || friend.characterName != LessonTeam.FriendName)
            fails.Add(
                $"{when}: friend local {friend.IsLocal}, bot {friend.isBot}, named {friend.characterName}"
            );
        if (Host() != friend || Character.AllCharacters.Count != 2)
            fails.Add($"{when}: {Character.AllCharacters.Count} scouts, not the player and one");
        PlayerKept(when, fails);
    }

    /// <summary>The player keeps identity, registration and global data, as <c>dummy.spawn</c> judges them.</summary>
    static void PlayerKept(string when, List<string> fails)
    {
        var player = Character.localCharacter;
        if (player == null || player == DummyFriend.Body || !player.gameObject.activeInHierarchy)
        {
            fails.Add($"{when}: the player is no longer the active local character");
            return;
        }
        if (
            !PlayerHandler.TryGetCharacter(
                Photon.Pun.PhotonNetwork.LocalPlayer.ActorNumber,
                out var registered
            )
            || registered != player
        )
            fails.Add($"{when}: PlayerHandler no longer returns the player");
        if (!player.TryGetGlobalPlayerData(out _))
            fails.Add($"{when}: the player's global data is gone");
    }

    static IEnumerator FriendGetsUp(string when, List<string> fails)
    {
        // The game wakes them 3 s after they passed out at the earliest (Character.cs:577).
        yield return WaitFor(() => DummyFriend.Active && !DummyFriend.Body.data.fullyPassedOut, 6f);
        if (!DummyFriend.Active || DummyFriend.Body.data.fullyPassedOut)
            fails.Add($"{when}: friend there {DummyFriend.Active}, not up within 6 s");
        if (Character.localCharacter.data.carriedPlayer != null)
            fails.Add($"{when}: the player still carries them");
    }

    static IEnumerator FriendGone(string when, List<string> fails)
    {
        yield return Wait(0.5f);
        int items = Item.ALL_ITEMS.Count(LiesHere);
        if (DummyFriend.Active || Character.AllCharacters.Count != 1 || items > 0)
            fails.Add(
                $"{when}: friend {DummyFriend.Active}, {Character.AllCharacters.Count} scouts, {items} items left"
            );
        PlayerKept(when, fails);
    }

    /// <summary>What a player does for a step of Team, until <paramref name="done"/>.</summary>
    IEnumerator DoTeamStep(string step, int time, Func<bool> done)
    {
        bool left = VRInput.LeftHanded,
            off = !left;
        var rig = VRRig.Instance;
        var stand = OnIsland(TrainingIsland.Stand(LessonId.Team));
        var friend = DummyFriend.Body;
        switch (step)
        {
            case "ping":
                var ground = PingGround();
                HandBesideHead(off);
                for (float from = Now; Now < from + 0.6f; )
                {
                    AimHand(rig, off, ground);
                    // A tap, once the hand is on its aim.
                    Script(off).Secondary = Now > from + 0.4f && Now < from + 0.55f;
                    yield return null;
                }
                Script(off).Secondary = false;
                yield return WaitFor(done, 2f);
                yield return HandsRelease();
                break;
            case "wave":
                yield return EmotePlayPick(off, null);
                break;
            case "feed":
                yield return TakeFor(left, LessonTeam.FoodName, stand);
                if (stepOk)
                    yield return FeedStand(1.6f);
                if (!stepOk || stepSkip != null)
                    yield break;
                yield return HoldBefore(
                    left,
                    HeldItem(),
                    () => SocialHands.Spot(friend, chest: false),
                    0.37f,
                    done
                );
                EndGlance();
                // At rest before the web step begins.
                HandsAtRest(thighs: false);
                Script(true).Grip = Script(false).Grip = 0f;
                break;
            case "web":
                yield return WebOrLower(friend);
                if (!stepOk)
                    yield break;
                yield return WarpTo(stand);
                yield return TurnToward(friend.Center, "at the friend");
                LookAtPoint(friend.Center);
                // The hand closes in the reach and stays out: PlayLesson sees that this frees nobody a second time.
                bool hand = time % 2 == 0 ? left : off;
                yield return ReachOutCatches(hand, friend, () => ReachOutPose(hand, friend.Center));
                if (stepOk)
                    yield return GripTo(hand, 1f, 0.1f);
                EndGlance();
                break;
            case "carry":
                // Again from the standing spot when the walk ends on top of the friend, too high to reach them.
                for (int tries = 0; tries < 3; tries++)
                {
                    stepSkip = null;
                    yield return WarpTo(stand);
                    yield return TurnToward(friend.Center, "at the friend");
                    // On the back for longer than two of its times would take, the pause after one included. After the
                    // last one the friend gets up.
                    yield return MpCarry(keep: time < 2 ? 5f : 1.2f);
                    if (stepSkip == null)
                        break;
                    Plugin.Log.LogInfo("[selftest] vr.705: " + stepSkip);
                }
                if (stepOk)
                    yield return HandsRelease();
                break;
        }
    }

    static bool Webbed(Character friend) =>
        friend.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Web) > 0f;

    static bool ToldToLower() =>
        CoachPlate(VRInput.LeftHanded, out var plate) && plate.Text == LessonTable.LowerHand;

    /// <summary>For longer than a reach outlasts its friend's trouble (<see cref="PalmReach.HelpGrace"/>): no web, and the
    /// hint.</summary>
    IEnumerator StillReaches(Character friend, string how)
    {
        yield return WaitFor(() => Webbed(friend), PalmReach.HelpGrace + 0.2f);
        if (Webbed(friend))
            Fail("a new web on the friend with " + how);
        else if (!ToldToLower())
            Fail("no hint to lower the hand with " + how);
    }

    /// <summary>With the hands at rest the web comes, or, where that rest reaches for the friend by itself, the hint to lower
    /// them; lowered then, the web comes. Never a wait without either.</summary>
    IEnumerator WebOrLower(Character friend)
    {
        yield return Until(
            () => Webbed(friend) || ToldToLower(),
            2f,
            "neither a web nor the hint to lower the hands"
        );
        Plugin.Log.LogInfo(
            $"[selftest] vr.705: at rest, web {Webbed(friend)}, told to lower {ToldToLower()}"
        );
        if (stepOk && !Webbed(friend))
            yield return ReachOutPark();
        if (stepOk)
            yield return Until(() => Webbed(friend), 3f, "no web on the friend");
    }

    /// <summary>After a go at the web: no new one while the hand still reaches, and the hint says to lower it: closed since the
    /// reach with the arm out, then drawn in, and out again with the palm open. Then both hands
    /// rest as a player's do, their arms still out: ahead at the waist, or sitting with them on the thighs.</summary>
    IEnumerator LowerToRest(int times)
    {
        var friend = DummyFriend.Body;
        if (times < 3)
        {
            // The one of the go just done (DoTeamStep).
            bool hand = times % 2 == 1 ? VRInput.LeftHanded : !VRInput.LeftHanded;
            yield return StillReaches(friend, "the fist held out");
            if (stepOk)
                yield return ReachOutPark();
            if (stepOk)
                yield return StillReaches(friend, "the fist drawn in");
            if (!stepOk)
                yield break;
            ReachOutPose(hand, friend.Center);
            yield return null;
            Script(hand).Grip = 0f;
            yield return Wait(0.3f);
            yield return StillReaches(friend, "the open palm held out");
            if (!stepOk)
                yield break;
        }
        headDrop = 0f;
        if (times == 3)
        {
            yield return ReachOutPark();
            yield break;
        }
        if (times == 2)
        {
            stoopFrom = VRInput.HeadPosition.y;
            headDrop = 0.45f;
            yield return null;
        }
        HandsAtRest(thighs: times == 2);
        yield return Wait(0.3f);
    }

    /// <summary>Both hands under the eyes with the palms turned in, a little down: 0.55 m under and 0.35 m ahead, or 0.75 m under on the thighs.</summary>
    void HandsAtRest(bool thighs)
    {
        HeadFrame(out var head, out var forward, out var right);
        foreach (bool left in new[] { true, false })
        {
            var inward = left ? right : -right;
            HoldTurn(left, PalmTurn(left, forward, inward + Vector3.down * 0.3f));
            SetHand(
                left,
                head
                    + (left ? -right : right) * 0.2f
                    + forward * (thighs ? 0.3f : 0.35f)
                    + Vector3.down * (thighs ? 0.75f : 0.55f)
            );
        }
    }

    // ---------------------------------------------------------------- vr.706

    /// <summary>
    /// vr.706: Tools from its row in Help. A shot with one hand on the launcher leaves the step open and brings a new
    /// launcher; one with both hands completes it. Then the free hand pushes the parasol open, and the glider, taken on the
    /// hill's top, carries the player off it, each step done only by its own action (<see cref="PlayLesson"/>). The lesson
    /// ends with the glider in both hands. Then the lesson again with its first two steps skipped: the glider is on the hill.
    /// After each end the player has nothing, and no tool and no shot rope is left.
    /// </summary>
    IEnumerator ToolsLessonStep()
    {
        const LessonId lesson = LessonId.Tools;
        var fails = new List<string>();
        var notes = new List<string>();
        if (
            !Setting("Interaction", "ParasolRunner", true)
            || !InteractConfig.Instance.HandAimedInteract
        )
        {
            stepSkip = "ParasolRunner or HandAimedInteract off";
            yield break;
        }
        NoteOffer();
        var drop = InteractConfig.Instance.ReleaseToDropEntry;
        if (drop != null)
        {
            setupSaved.Add((drop, drop.GetSerializedValue()));
            drop.Value = true;
        }
        yield return EnterIsland(lesson);
        if (!stepOk)
            yield break;
        // The glide costs stamina; the runner turns it on again after the step.
        SandboxActions.SetGodMode(false);
        WatchLog(true);
        yield return Until(
            () => Running(lesson),
            3f,
            "the lesson's row at the title does not start it on arrival"
        );
        if (!stepOk)
            yield break;
        var run = TrainingRun.Current;
        var table = LyingHere(LessonTools.LauncherName);
        if (table == null)
        {
            Fail("no launcher at the station");
            yield break;
        }
        yield return ShotAt(
            "vr-706-station",
            (CentreOf(run.Board.Plate.transform) + table.Center()) / 2f,
            3.5f
        );

        yield return PlayLesson(run, (id, time, done) => DoToolsStep(id, time, done, fails, notes));
        if (!stepOk)
            yield break;
        if (run.Flow.Completed != 3 || !run.Board.TipsShown)
            fails.Add($"{run.Flow.Completed} of 3 steps done, tips {run.Board.TipsShown}");
        if (!HoldsNamed(LessonTools.GliderName))
            fails.Add("set-up: the lesson does not end with the glider in hand");
        run.EndLesson();
        yield return Wait(0.5f);
        NothingOfTools("after the lesson", fails);
        yield return HandsRelease();

        if (!TrainingRun.Begin(lesson))
            fails.Add("the lesson does not start again");
        yield return WaitFor(() => Running(lesson), 6f);
        for (int i = 0; i < 2; i++)
        {
            run.Flow.Skip();
            yield return Frames(3);
        }
        var waits = LyingHere(LessonTools.GliderName);
        if (
            run.Flow.Step?.Id != "glide"
            || waits == null
            || FlatDistance(waits.Center(), LessonTools.HillTop) > 1f
        )
            fails.Add(
                $"two steps skipped: step {run.Flow.Step?.Id}, a glider {waits != null}, not on the hill's top"
            );
        run.EndLesson();
        yield return Wait(0.5f);
        NothingOfTools("after the skipped one", fails);
        if (exceptionsSeen > 0)
            fails.Add($"{exceptionsSeen} exceptions during the lesson");
        Conclude(fails, notes);
    }

    static bool HoldsNamed(string name) =>
        HeldItem() is { } held
        && held != null
        && held.name.StartsWith(name, StringComparison.Ordinal);

    static void NothingOfTools(string when, List<string> fails)
    {
        NothingAtCliff(when, fails);
        int items = Item.ALL_ITEMS.Count(LiesHere);
        if (items > 0 || CarriedNow() != null)
            fails.Add($"{when}: {items} items, on the player {CarriedNow() ?? "nothing"} left");
    }

    /// <summary>What a player does for a step of Tools, until <paramref name="done"/>.</summary>
    IEnumerator DoToolsStep(
        string step,
        int time,
        Func<bool> done,
        List<string> fails,
        List<string> notes
    )
    {
        bool left = VRInput.LeftHanded;
        var stand = OnIsland(TrainingIsland.Stand(LessonId.Tools));
        switch (step)
        {
            case "launcher":
                // One with a single hand before the first that counts.
                foreach (bool both in time == 0 ? new[] { false, true } : new[] { true })
                {
                    yield return TakeFor(left, LessonTools.LauncherName, stand);
                    if (stepOk)
                        yield return ShootRock(left, both, stand, notes);
                    if (!stepOk)
                        yield break;
                    if (both)
                        break;
                    yield return HandsRelease();
                    yield return WaitFor(() => LyingHere(LessonTools.LauncherName) != null, 3f);
                    if (done())
                    {
                        Fail("a shot with one hand on the launcher completes it");
                        yield break;
                    }
                }
                yield return WaitFor(done, 1f);
                yield return HandsRelease();
                yield return WaitFor(() => LyingHere(LessonTools.LauncherName) != null, 3f);
                int ropes = AtCliff<RopeAnchorWithRope>().Count;
                if (ropes != time + 2)
                    fails.Add($"{ropes} ropes on the island after {time + 2} shots");
                break;
            case "parasol":
                yield return TakeFor(left, LessonTools.ParasolName, stand);
                if (!stepOk)
                    yield break;
                yield return OpenParasol(left, done);
                yield return HandsRelease();
                yield return Until(() => HeldItem() == null, 2f, "the open hand keeps the parasol");
                break;
            case "glide":
                yield return TakeGlider(left);
                if (stepOk)
                    yield return JumpWithGlider(left, done, notes);
                break;
        }
    }

    /// <summary>From the standing spot at <see cref="LessonTools.Rock"/>, with the free hand on the launcher's fore-end or off
    /// it, and the trigger held until the shot has taken the launcher out of the hand.</summary>
    IEnumerator ShootRock(bool left, bool both, Vector3 stand, List<string> notes)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        string hands = both ? "both hands" : "one hand";
        var rock = LessonTools.Rock;
        yield return WarpTo(stand);
        yield return TurnToward(rock, "at the rock");
        yield return WaitFor(() => c.data.sinceItemAttach > 0.6f, 1f);
        var held = HeldItem();
        var info = new ItemHoldInfo();
        if (held == null || !info.Bind(held))
        {
            Fail($"{hands}: no launcher in hand before the rock");
            yield break;
        }
        yield return GripForUse(left);
        HeadFrame(out var head, out var forward, out _);
        // Held out as a player aims (see vr.163).
        SetHand(left, head + forward * 0.45f + Vector3.down * 0.15f);
        yield return Aim(0.8f);
        if (both)
        {
            // Onto the line of the barrel, so the join keeps the aim.
            yield return MoveTo(!left, ForeEnd, 0.4f);
            yield return GripTo(!left, 1f, 0.1f);
            yield return Until(
                () => LocalHold.TwoHand,
                2f,
                "the free hand does not join on the launcher: " + PhysicalInteraction.LastGripNote
            );
            if (!stepOk)
                yield break;
            yield return Wait(0.4f);
        }
        if (LocalHold.TwoHand != both || held == null || !held.CanUsePrimary())
        {
            Fail(
                $"{hands}: both hands on {LocalHold.TwoHand}, launcher there {held != null}, the rock not in its aim"
            );
            yield break;
        }
        var before = Ids<RopeAnchorProjectile>();
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return WaitFor(
            () => held == null || HeldItem() != held,
            GameTiming.Budget(GameTiming.UseSeconds(held), 1f)
        );
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        // The anchor flies there first.
        yield return Wait(0.5f);
        var anchor = Fresh<RopeAnchorProjectile>(before);
        if (anchor == null)
            Fail($"{hands}: the trigger shoots no rope");
        else
            notes.Add(
                F(
                    $"{hands}: rope {Vector3.Distance(anchor.transform.position, rock):0.0} m from the aim"
                )
            );

        IEnumerator Aim(float seconds)
        {
            for (float until = Now + seconds; Now < until; )
            {
                AimHeldAt(rig, left, rock);
                yield return null;
            }
        }

        Vector3 ForeEnd() =>
            held != null && info.SecondLineWorld(left, out var a, out var b)
                ? (a + b) * 0.5f
                : rig.Hand(!left).position;
    }

    /// <summary>The free hand on the shaft and up, as vr.23 does.</summary>
    IEnumerator OpenParasol(bool left, Func<bool> done)
    {
        var item = HeldItem();
        yield return WaitFor(() => Character.localCharacter.data.sinceItemAttach > 0.6f, 1f);
        yield return GripTo(left, 1f, 0.1f);
        var last = item.Center();
        yield return MoveTo(!left, () => item != null ? last = item.Center() : last, 0.5f);
        yield return GripTo(!left, 1f, 0.1f);
        yield return MoveTrack(!left, Script(!left).Position + Vector3.up * 0.25f, 0.5f);
        yield return WaitFor(done, GameTiming.Budget(GameTiming.UseSeconds(item), 1f));
    }

    /// <summary>On the hill's top beside the glider, on the ramp's side: the hand points at it and grips, for its wing keeps a
    /// body out of arm's reach of its middle.</summary>
    IEnumerator TakeGlider(bool left)
    {
        var rig = VRRig.Instance;
        var lying = LyingHere(LessonTools.GliderName);
        if (lying == null)
        {
            Fail("no glider on the hill");
            yield break;
        }
        var middle = lying.Center();
        var ramp = Flat(IslandBuild.OnCliff(15f, 1f) - IslandBuild.OnCliff(15f, 0f));
        yield return WarpTo(LessonTools.HillTop + ramp * 2f);
        yield return TurnToward(middle, "at the glider");
        yield return OpenFirst(left);
        HandBesideHead(left);
        // The thumb rests: a raised one is a gesture, and no hand points then.
        Script(left).StickTouch = true;
        yield return AimFor(rig, left, () => middle, 1f, () => ArmedItem(left) == lying);
        yield return GripTo(left, 1f, 0.1f);
        yield return AimFor(rig, left, () => middle, 3f, () => HoldsNamed(LessonTools.GliderName));
        Script(left).StickTouch = false;
        if (!HoldsNamed(LessonTools.GliderName))
            Fail("the grip does not take the glider: " + PhysicalInteraction.LastGripNote);
        else
            yield return StandUp(left);
    }

    /// <summary>Both hands on the wing and off the hill toward the campfire, stick forward and jumping, until
    /// <paramref name="done"/>; then down to the ground. The glider stays in hand.</summary>
    IEnumerator JumpWithGlider(bool left, Func<bool> done, List<string> notes)
    {
        var c = Character.localCharacter;
        yield return WarpTo(IslandBuild.OnCliff(TrainingIsland.CliffFace + 2f, 0f));
        yield return TurnToward(IslandBuild.World(0f, 0f), "to jump");
        var held = HeldItem();
        if (!HoldsNamed(LessonTools.GliderName))
        {
            Fail("the glider left the hand on the hill");
            yield break;
        }
        var last = held.Center();
        yield return MoveTo(!left, () => held != null ? last = held.Center() : last, 0.5f);
        yield return GripTo(!left, 1f, 0.1f);
        yield return Wait(0.3f);
        if (done())
        {
            Fail("holding the glider on the ground completes it");
            yield break;
        }
        var from = c.Center;
        float start = Now;
        while (Now < start + 10f && !done())
        {
            Script(OffLeft).Stick = new Vector2(0f, 1f);
            // Pressed for a moment, and again after a landing.
            Script(DomLeft).Primary = c.data.isGrounded && (Now - start) % 0.6f > 0.4f;
            yield return null;
        }
        Script(OffLeft).Stick = Vector2.zero;
        Script(DomLeft).Primary = false;
        notes.Add(
            F(
                $"glide: {Now - start:0.0} s from the first step, {FlatDistance(from, c.Center):0.0} m across, {from.y - c.Center.y:0.0} m down, both hands {LocalHold.TwoHand}"
            )
        );
        yield return WaitFor(() => c.data.isGrounded && TrainingRun.Current.Open, 10f);
    }

    // ---------------------------------------------------------------- vr.707

    /// <summary>
    /// vr.707: out by the pause menu's own quit with a lesson running, then in again from Help and out by the campfire
    /// board's cross orb. Each time the title is back, the visit is over, the progress guard is released and nothing of the
    /// island is left; the first way throws nothing. The quicksave is untouched.
    /// </summary>
    IEnumerator LeaveIslandStep()
    {
        var fails = new List<string>();
        var notes = new List<string>();
        var save = Quicksave.SaveFile.FullName;
        var saveWas = FileFingerprint.Of(save);
        NoteOffer();
        yield return EnterIsland(LessonId.FirstSteps);
        if (!stepOk)
            yield break;
        yield return WaitFor(() => Running(LessonId.FirstSteps), 3f);
        if (!Running(LessonId.FirstSteps))
            fails.Add("the lesson's row at the title does not start it on arrival");
        yield return QuitByPauseMenu(fails, notes);
        if (!stepOk)
            yield break;

        yield return EnterIsland(null);
        if (!stepOk)
            yield break;
        yield return PressBoardOrb(
            TrainingRun.Current.CampBoard.Cross,
            IslandBuild.CampBoard,
            () => TrainingRun.Current == null || !TrainingRun.Current.Open,
            fails
        );
        EndHands();
        yield return BackAtTitle("the campfire's cross orb", fails, notes);
        if (!saveWas.Same(FileFingerprint.Of(save)))
            fails.Add("the player's quicksave changed");
        Conclude(fails, notes);
    }

    /// <summary>Out by the pause menu's own quit, with nothing of the run's own leave; nothing may throw.</summary>
    IEnumerator QuitByPauseMenu(List<string> fails, List<string> notes)
    {
        yield return OpenPauseMenu();
        if (!stepOk)
            yield break;
        var page = FindAnyObjectByType<PauseMenuMainPage>();
        if (page == null)
        {
            Fail("the pause menu shows no main page");
            yield break;
        }
        // The game's own two buttons (PauseMenuMainPage.cs:12, :44); the second is wired as the question opens.
        var quit = GameMember.Field<PauseMenuMainPage, Button>("m_quitButton")(page);
        var confirm = GameMember.Field<PauseMenuMainPage, Button>("m_confirmOkButton")(page);
        EndHands();
        WatchLog(true);
        quit.onClick.Invoke();
        yield return Frames(2);
        confirm.onClick.Invoke();
        yield return BackAtTitle("the pause menu's quit", fails, notes);
        if (exceptionsSeen > 0)
            fails.Add($"{exceptionsSeen} exceptions after the pause menu's quit");
        WatchLog(false);
    }

    static IEnumerator BackAtTitle(string way, List<string> fails, List<string> notes)
    {
        float from = Now;
        yield return WaitFor(
            () =>
                TrainingRun.Current == null
                && InScene(MainMenu.SceneName)
                && !LoadingScreenHandler.loading
                && FindAnyObjectByType<MainMenu>() != null,
            60f
        );
        notes.Add(F($"{way}: title back after {Now - from:0.0} s"));
        yield return Wait(1f);
        if (!InScene(MainMenu.SceneName))
            fails.Add($"{way}: no title within 60 s");
        if (TrainingRun.Current != null)
            fails.Add($"{way}: the visit goes on");
        if (SelfTestProgressGuard.Room)
            fails.Add($"{way}: the progress guard is still held");
        var left = FindObjectsByType<Transform>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None
            )
            .Where(t => t.name.StartsWith("PeakXR_Training", StringComparison.Ordinal))
            .Select(t => t.name)
            .Take(5)
            .ToList();
        if (left.Count > 0)
            fails.Add($"{way}: left behind {string.Join(", ", left)}");
    }
}
