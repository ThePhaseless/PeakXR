using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core.Tests;

public class LessonTests
{
    public static TheoryData<LessonId> Lessons()
    {
        var data = new TheoryData<LessonId>();
        foreach (var id in Enum.GetValues<LessonId>())
            data.Add(id);
        return data;
    }

    static LessonFlow Started(LessonId id = LessonId.Climbing)
    {
        var flow = new LessonFlow();
        flow.Start(id);
        return flow;
    }

    [Theory]
    [MemberData(nameof(Lessons))]
    public void EveryLesson_HasItsWords_WithinTheBoardsLimits(LessonId id)
    {
        var lesson = LessonTable.Get(id);
        Assert.Equal(id, lesson.Id);
        Assert.False(string.IsNullOrWhiteSpace(lesson.Name));
        Assert.False(string.IsNullOrWhiteSpace(lesson.Subtitle));
        Assert.False(string.IsNullOrWhiteSpace(lesson.Sprite));
        Assert.InRange(lesson.Steps.Count, 3, 6);
        Assert.InRange(lesson.Tips.Count, 0, 3);
        foreach (var step in lesson.Steps)
        {
            Assert.InRange(step.Title.Length, 1, 28);
            foreach (var glyph in new[] { "D-PAD UP", null })
            {
                var sentence = LessonTable.Fill(step.Sentence, false, glyph);
                Assert.DoesNotContain("{", sentence, StringComparison.Ordinal);
                Assert.InRange(sentence.Length, 1, 90);
            }
        }
        Assert.All(lesson.Tips, tip => Assert.InRange(tip.Length, 1, 110));
    }

    [Fact]
    public void StepIds_AndLessonNames_AreUnique()
    {
        var lessons = LessonTable.All;
        Assert.Equal(Enum.GetValues<LessonId>().Length, lessons.Count);
        var ids = lessons.SelectMany(l => l.Steps).Select(s => s.Id).ToList();
        Assert.DoesNotContain(ids, string.IsNullOrWhiteSpace);
        Assert.Equal(ids.Count, new HashSet<string>(ids, StringComparer.Ordinal).Count);
        Assert.Equal(lessons.Count, lessons.Select(l => l.Name).Distinct().Count());
    }

    [Fact]
    public void PingAndEmoteSentences_NameThePingButtonOfTheControllerInHand()
    {
        string ping = Sentence("ping");
        string wave = Sentence("wave");
        Assert.Equal(
            "Point your hand and tap left D-PAD UP.",
            LessonTable.Fill(ping, true, "D-PAD UP")
        );
        Assert.Equal(
            "Hold right B/X/Y, move your hand to an emote and let go.",
            LessonTable.Fill(wave, false, "B/X/Y")
        );
        // A Vive wand or WMR has no printed ping button: it clicks the pad (#448).
        Assert.Equal("Point your hand and tap the left pad.", LessonTable.Fill(ping, true, null));
        Assert.Equal(
            "Hold the right pad, move your hand to an emote and let go.",
            LessonTable.Fill(wave, false, null)
        );
    }

    static string Sentence(string id) =>
        LessonTable.Get(LessonId.Team).Steps.Single(s => s.Id == id).Sentence;

    [Fact]
    public void NewFlow_HasNoLesson()
    {
        var flow = new LessonFlow();
        Assert.Equal(LessonPhase.None, flow.Phase);
        Assert.Null(flow.Lesson);
        Assert.Null(flow.Step);
        Assert.Equal(0f, flow.Progress(0.5f));
        flow.Succeed();
        flow.Skip();
        flow.Tick(10f);
        Assert.Equal(LessonPhase.None, flow.Phase);
    }

    [Fact]
    public void Success_Confirms_ThenMovesOn()
    {
        var flow = Started();
        Assert.Equal(LessonPhase.Step, flow.Phase);
        Assert.Equal(LessonId.Climbing, flow.Lesson.Id);
        Assert.Equal(0, flow.Index);
        flow.Succeed();
        Assert.Equal(LessonPhase.Confirm, flow.Phase);
        Assert.Equal(1, flow.Completed);
        // A second success during the confirm counts nothing.
        flow.Succeed();
        Assert.Equal(1, flow.Completed);
        flow.Tick(1.3f);
        Assert.Equal(LessonPhase.Confirm, flow.Phase);
        flow.Tick(0.11f);
        Assert.Equal(LessonPhase.Step, flow.Phase);
        Assert.Equal(1, flow.Index);
        Assert.Same(flow.Lesson.Steps[1], flow.Step);
    }

    [Fact]
    public void Skip_MovesOn_WithoutCounting()
    {
        var flow = Started();
        flow.Skip();
        Assert.Equal(LessonPhase.Step, flow.Phase);
        Assert.Equal(1, flow.Index);
        Assert.Equal(0, flow.Completed);
        // During the confirm the step already counted; the skip only ends the wait, once.
        flow.Succeed();
        flow.Skip();
        Assert.Equal(LessonPhase.Step, flow.Phase);
        Assert.Equal(2, flow.Index);
        Assert.Equal(1, flow.Completed);
        flow.Tick(LessonFlow.ConfirmSeconds);
        Assert.Equal(2, flow.Index);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LastStep_LeadsToDone_AndStaysThere(bool skipLast)
    {
        var flow = Started(LessonId.Camp);
        while (flow.Index < flow.Lesson.Steps.Count - 1)
            flow.Skip();
        if (skipLast)
            flow.Skip();
        else
        {
            flow.Succeed();
            flow.Tick(LessonFlow.ConfirmSeconds);
        }
        Assert.Equal(LessonPhase.Done, flow.Phase);
        Assert.Null(flow.Step);
        flow.Skip();
        flow.Succeed();
        flow.Tick(60f);
        Assert.Equal(LessonPhase.Done, flow.Phase);
        Assert.Equal(skipLast ? 0 : 1, flow.Completed);
        Assert.Equal(1f, flow.Progress(0f));
    }

    [Theory]
    [InlineData(LessonPhase.Step)]
    [InlineData(LessonPhase.Confirm)]
    [InlineData(LessonPhase.Done)]
    public void Stop_EndsAnyPhase_AndAStartBeginsAnew(LessonPhase phase)
    {
        var flow = Started();
        flow.Skip();
        if (phase != LessonPhase.Step)
            flow.Succeed();
        while (phase == LessonPhase.Done && flow.Phase != LessonPhase.Done)
            flow.Skip();
        Assert.Equal(phase, flow.Phase);

        flow.Stop();
        Assert.Equal(LessonPhase.None, flow.Phase);
        Assert.Null(flow.Lesson);

        flow.Start(LessonId.Camp);
        Assert.Equal(LessonPhase.Step, flow.Phase);
        Assert.Equal(LessonId.Camp, flow.Lesson.Id);
        Assert.Equal(0, flow.Index);
        Assert.Equal(0, flow.Completed);
    }

    /// <summary>A flow at the step called <paramref name="id"/>.</summary>
    static LessonFlow At(LessonId lesson, string id)
    {
        var flow = Started(lesson);
        while (flow.Step.Id != id)
            flow.Skip();
        return flow;
    }

    [Fact]
    public void HardMoves_AreDoneThreeTimes_TheOthersOnce()
    {
        var hard = LessonTable.All.SelectMany(l => l.Steps).Where(s => s.Times != 1).ToList();
        Assert.All(hard, step => Assert.Equal(LessonStep.Hard, step.Times));
        Assert.Equal(
            new[] { "carry", "hang", "launcher", "rope-to-rock", "throw", "web" },
            hard.Select(s => s.Id).Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void Count_NamesBothNumbers() =>
        Assert.Equal("2 / 3", LessonTable.Counted(LessonTable.Count, 2, 3));

    [Fact]
    public void HardMove_ConfirmsEveryTime_AndMovesOnAfterTheLast()
    {
        var flow = At(LessonId.Climbing, "rope-to-rock");
        int index = flow.Index;
        for (int time = 1; time <= LessonStep.Hard; time++)
        {
            Assert.Equal(time - 1, flow.Times);
            flow.Succeed();
            Assert.Equal(LessonPhase.Confirm, flow.Phase);
            Assert.Equal(time, flow.Times);
            // Held on during the confirm: nothing more counts.
            flow.Succeed();
            Assert.Equal(time, flow.Times);
            Assert.Equal(time == LessonStep.Hard ? 1 : 0, flow.Completed);
            Assert.Equal(index, flow.Index);
            flow.Tick(LessonFlow.ConfirmSeconds);
            Assert.Equal(LessonPhase.Step, flow.Phase);
        }
        Assert.Equal(index + 1, flow.Index);
        Assert.Equal(0, flow.Times);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Skip_LeavesTheWholeHardMove(bool confirming)
    {
        var flow = At(LessonId.Climbing, "rope-to-rock");
        int index = flow.Index;
        flow.Succeed();
        if (!confirming)
            flow.Tick(LessonFlow.ConfirmSeconds);
        flow.Skip();
        Assert.Equal(LessonPhase.Step, flow.Phase);
        Assert.Equal(index + 1, flow.Index);
        Assert.Equal(0, flow.Times);
        Assert.Equal(0, flow.Completed);
    }

    [Fact]
    public void Progress_CoversTheRepetitions()
    {
        var flow = At(LessonId.Tools, "launcher"); // the first of 3 steps
        TestUtil.Near(0.5f / 9f, flow.Progress(0.5f));
        flow.Succeed();
        TestUtil.Near(1f / 9f, flow.Progress(0f));
        flow.Tick(LessonFlow.ConfirmSeconds);
        TestUtil.Near(1.5f / 9f, flow.Progress(0.5f));
        flow.Succeed();
        flow.Tick(LessonFlow.ConfirmSeconds);
        flow.Succeed();
        TestUtil.Near(1f / 3f, flow.Progress(0f));
        flow.Tick(LessonFlow.ConfirmSeconds);
        TestUtil.Near(1f / 3f, flow.Progress(0f));
        // Stopped in the middle, the count goes too.
        flow = At(LessonId.Tools, "launcher");
        flow.Succeed();
        flow.Start(LessonId.Tools);
        Assert.Equal(0, flow.Times);
    }

    [Fact]
    public void Start_InTheMiddleOfAnotherLesson_BeginsAtItsFirstStep()
    {
        var flow = Started();
        flow.Succeed();
        flow.Start(LessonId.Team);
        Assert.Equal(LessonPhase.Step, flow.Phase);
        Assert.Equal(0, flow.Index);
        Assert.Equal(0, flow.Completed);
    }

    [Fact]
    public void Progress_CountsStepsAndThePartOfTheCurrentOne()
    {
        var flow = Started(LessonId.FirstSteps); // 6 steps
        TestUtil.Near(0f, flow.Progress(0f));
        TestUtil.Near(0.5f / 6f, flow.Progress(0.5f));
        Assert.Equal(0f, flow.Progress(-1f));
        Assert.Equal(1f, flow.Progress(9f));
        for (int i = 0; i < 3; i++)
            flow.Skip();
        TestUtil.Near(0.5f, flow.Progress(0f));
    }
}
