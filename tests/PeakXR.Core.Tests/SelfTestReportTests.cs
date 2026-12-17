namespace PeakXR.Core.Tests;

public class SelfTestReportTests
{
    [Theory]
    [InlineData(1.0971f, 1.0971f, "vr.12-eat PASS 1.00s [scale 1.10] eaten")]
    [InlineData(0.9697f, 1.0971f, "vr.12-eat PASS 1.00s [scale 0.97->1.10] eaten")]
    [InlineData(0f, 0.9697f, "vr.12-eat PASS 1.00s [scale 0.97] eaten")] // the rig came up in the step
    [InlineData(0f, 0f, "vr.12-eat PASS 1.00s eaten")] // flat
    public void TheLine_SaysTheWorldScaleTheStepRanAt(float from, float to, string line)
    {
        var r = new SelfTestReport();
        r.Begin("vr.12-eat", 0f);
        r.End(true, 1f, "eaten");
        r.Steps[0].Scale = SelfTestReport.ScaleNote(from, to);
        Assert.Equal(line, r.Line(0));
    }

    [Fact]
    public void PassingStep_FormatsIdStatusAndDuration()
    {
        var r = new SelfTestReport();
        r.Begin("00-title", 1f);
        r.End(true, 3.5f, null);

        Assert.Equal("00-title PASS 2.50s", r.Line(0));
        Assert.Equal(1, r.Passed);
        Assert.Equal(0, r.Failed);
    }

    [Fact]
    public void LoggedException_FailsStepAndKeepsOnlyItsFirstLine()
    {
        var r = new SelfTestReport();
        r.Begin("item.Rope", 0f);
        r.Exception("NullReferenceException: boom\n  at Foo.Bar ()");
        r.Exception("second");
        r.End(true, 1f, null);

        Assert.False(r.Steps[0].Passed);
        Assert.Equal("item.Rope FAIL 1.00s | NullReferenceException: boom", r.Line(0));
    }

    [Fact]
    public void LoggedError_IsReportedButDoesNotFail()
    {
        var r = new SelfTestReport();
        r.Begin("mob.BeeSwarm", 0f);
        r.Error("Missing sound");
        r.End(true, 1f, "spawned");

        Assert.True(r.Steps[0].Passed);
        Assert.Equal("mob.BeeSwarm PASS 1.00s spawned | Missing sound", r.Line(0));
    }

    [Fact]
    public void LogOutsideAStep_ChangesNoStepButCountsBetweenSteps()
    {
        var r = new SelfTestReport();
        r.Exception("before");
        r.Begin("a", 0f);
        r.End(false, 0f, "timeout");
        r.Exception("after\n  at PeakXR.Sandbox.ShotWriter.OnReadback ()");

        Assert.Equal("a FAIL 0.00s timeout", r.Line(0));
        Assert.Equal(1, r.Failed);
        Assert.Equal(2, r.StrayExceptions);
    }

    [Fact]
    public void ErrorsBetweenSteps_AreNamedByTheStepTheyFollowed()
    {
        // An end shot runs after its step's verdict: what it logs must still show up.
        var r = new SelfTestReport();
        r.Begin("vr.12", 0f);
        r.End(true, 1f, null);
        r.Exception(
            "NullReferenceException: shot\n  at X",
            "PeakXR.Sandbox.ShotWriter.OnReadback ()"
        );
        r.Error("Missing sound\nmore");
        r.Error("second");
        r.ModError("PeakXR error\nstack");

        Assert.Equal("vr.12 PASS 1.00s", r.Line(0));
        Assert.Equal(1, r.StrayExceptions);
        Assert.Equal(2, r.StrayErrors);
        Assert.Equal(
            "mod-warnings: 0, mod-errors-between-steps: 1 (after vr.12: PeakXR error), "
                + "exceptions-between-steps: 1 (after vr.12: NullReferenceException: shot), "
                + "errors-between-steps: 2 (after vr.12: Missing sound)",
            r.SummaryModLine()
        );
    }

    [Fact]
    public void VanillaExceptionBetweenSteps_CountsAsVanilla()
    {
        var r = new SelfTestReport();
        r.Exception("ArgumentNullException", "Peak.ItemOptimizer:OnDisable()");

        Assert.Equal(1, r.VanillaExceptions);
        Assert.Equal(0, r.StrayExceptions);
    }

    [Theory]
    [InlineData("PeakXR", "[rig.camera] lost the head camera", true, true)]
    [InlineData("PeakXR.Perf", "slow frame", false, true)]
    [InlineData("PeakXR.Preloader", "patch failed", true, false)]
    [InlineData("BepInEx", "boom", true, false)]
    [InlineData(null, "boom", true, false)]
    [InlineData("PeakXR", "", true, false)]
    [InlineData("PeakXR", "[selftest] vr.10 threw", true, false)]
    [InlineData("PeakXR", "[mptest] ask timed out", false, false)]
    [InlineData("PeakXR", "[sandbox.room] left out", false, false)]
    [InlineData("PeakXR", "[progress-guard] blocked", false, false)]
    [InlineData(
        "PeakXR",
        "[debug] uncaught exception: NullReferenceException\n  at PeakXR.X",
        true,
        false
    )]
    [InlineData(
        "PeakXR",
        "[debug] uncaught exception seen 10 times: NullReferenceException",
        true,
        false
    )]
    [InlineData("PeakXR", "[xr.bootstrap] No XR runtime started; VR stays off", true, false)]
    [InlineData("PeakXR", "[xr.bootstrap] Crash guard closed without a frame shown", false, true)]
    public void IsModLine_KeepsPeakXRsOwnLinesOnly(
        string source,
        string text,
        bool error,
        bool kept
    )
    {
        Assert.Equal(kept, SelfTestReport.IsModLine(source, text, error));
    }

    [Fact]
    public void SkippedStep_CountsAsNeither()
    {
        var r = new SelfTestReport();
        r.Skip("mob.PlayerGhost", "needs a dead player");

        Assert.Equal("mob.PlayerGhost SKIP 0.00s needs a dead player", r.Line(0));
        Assert.Equal(0, r.Passed + r.Failed);
    }

    [Fact]
    public void SkipAfterAPeakXRException_FailsWithTheExceptionLine()
    {
        var r = new SelfTestReport();
        r.Begin("vr.42-rope", 0f);
        r.Exception("NullReferenceException: boom\n  at PeakXR.Interact.Foo ()");
        r.Skip("vr.42-rope", "no rope");

        Assert.False(r.Steps[0].Skipped);
        Assert.False(r.Steps[0].Passed);
        Assert.Equal(1, r.Failed);
        Assert.Equal(
            "vr.42-rope FAIL 0.00s skipped (no rope) after a PeakXR exception | NullReferenceException: boom",
            r.Line(0)
        );
    }

    [Fact]
    public void SkipOfARunningStep_KeepsItsFirstLogAndVanillaNote()
    {
        var r = new SelfTestReport();
        r.Begin("vr.43-vine", 0f);
        r.Error("Missing sound");
        r.Exception("vanilla boom", "  at ItemOptimizer.Update ()");
        r.Skip("vr.43-vine", "no vine");

        Assert.True(r.Steps[0].Skipped);
        Assert.Equal(0, r.Passed + r.Failed);
        Assert.Equal(
            "vr.43-vine SKIP 0.00s no vine vanilla: vanilla boom | Missing sound",
            r.Line(0)
        );
    }

    [Fact]
    public void SafeName_KeepsLettersDigitsAndDashes()
    {
        Assert.Equal(
            "05-mob-Character_Scoutmaster",
            SelfTestReport.SafeName("05-mob-Character_Scoutmaster")
        );
        Assert.Equal("03-items-Cure-All_x", SelfTestReport.SafeName("03-items-Cure-All x"));
        Assert.Equal("a_b_c", SelfTestReport.SafeName("a/b:c"));
    }

    [Fact]
    public void VanillaException_IsNotedButDoesNotFail()
    {
        var r = new SelfTestReport();
        r.Begin("item.Stone", 0f);
        r.Exception(
            "InvalidOperationException: boom",
            "ItemOptimizationManager.DeregisterItem ()\nPeakXR.Sandbox.SandboxActions.SpawnItemAt ()\nPeakXR.Sandbox.SelfTestRunner+<SpawnItem>d__3.MoveNext ()"
        );
        r.End(true, 1f, null);

        Assert.True(r.Steps[0].Passed);
        Assert.Equal(1, r.VanillaExceptions);
        Assert.Equal("item.Stone PASS 1.00s vanilla: InvalidOperationException: boom", r.Line(0));
    }

    [Fact]
    public void VanillaException_WithUnityCoroutineFrames_IsNotedButDoesNotFail()
    {
        // Verbatim shape of the stack Unity logged for the spawned stone in the first in-game run.
        var r = new SelfTestReport();
        r.Begin("item.Stone", 0f);
        r.Exception(
            "ArgumentNullException: Value cannot be null.",
            "Peak.ItemOptimizer:OnDisable()\n"
                + "Photon.Pun.PhotonNetwork:InstantiateItemRoom(String, Vector3, Quaternion, Boolean)\n"
                + "PeakXR.Sandbox.SandboxActions:SpawnItemAt(Item, Vector3)\n"
                + "PeakXR.Sandbox.<SpawnItem>d__24:MoveNext()\n"
                + "PeakXR.Sandbox.<Guard>d__35:MoveNext()\n"
                + "UnityEngine.SetupCoroutine:InvokeMoveNext(IEnumerator, IntPtr)"
        );
        r.End(true, 1f, null);

        Assert.True(r.Steps[0].Passed);
        Assert.Equal(1, r.VanillaExceptions);
    }

    [Fact]
    public void OfflineSteamTicketException_IsCountedApartFromVanillaExceptions()
    {
        // Verbatim shape from a rig run with Steam logged off: the game asks for a new ticket every frame.
        var r = new SelfTestReport();
        r.Begin("dummy.spawn", 0f);
        r.Exception(
            "ArgumentOutOfRangeException: Non-negative number required.",
            "System.Array.Resize[T] (T[]& array, System.Int32 newSize)\n"
                + "SteamAuthTicketService.GetSteamAuthTicket ()\n"
                + "SteamAuthTicketService.GenerateNewTicket ()\n"
                + "SteamAuthTicketService.Update ()\n"
                + "GameHandler.Update ()"
        );
        r.Exception(
            "ArgumentOutOfRangeException: Non-negative number required.",
            "System.Array.Resize[T] (T[]& array, System.Int32 newSize)\n"
                + "Portningsbolaget.Photon.SteamPhotonAuthManager.GetSteamAuthTicket (Steamworks.HAuthTicket& ticket)"
        );
        r.End(true, 1f, null);

        Assert.Equal(0, r.VanillaExceptions);
        Assert.Equal(2, r.OfflineTicketExceptions);
        Assert.Equal("dummy.spawn PASS 1.00s", r.Line(0));
    }

    [Fact]
    public void ExceptionWithOtherPeakXRFrame_StillFails()
    {
        var r = new SelfTestReport();
        r.Begin("item.Rope", 0f);
        r.Exception("NullReferenceException", "PeakXR.Comfort.Vignette.Update ()");
        r.End(true, 1f, null);

        Assert.False(r.Steps[0].Passed);
        Assert.Equal(0, r.VanillaExceptions);
    }

    [Fact]
    public void ExceptionWithoutStack_StillFails()
    {
        var r = new SelfTestReport();
        r.Begin("a", 0f);
        r.Exception("boom", "");
        r.End(true, 1f, null);

        Assert.False(r.Steps[0].Passed);
    }

    [Fact]
    public void ThrowSite_SkipsUnitysThrowHelperFrame()
    {
        const string trace =
            "  at UnityEngine.Bindings.ThrowHelper.ThrowNullReferenceException (System.Object obj) [0x00018] in <89f3>:0\n"
            + "  at UnityEngine.Component.TryGetComponent[T] (T& component) [0x00001] in <89f3>:0\n"
            + "  at PeakXR.Sandbox.SelfTestRunner+<UseItem>d__42.MoveNext () [0x001a2] in <abcd>:0\n";

        Assert.Equal(
            "at UnityEngine.Component.TryGetComponent[T] (T& component) [0x00001] in <89f3>:0 < at PeakXR.Sandbox.SelfTestRunner+<UseItem>d__42.MoveNext () [0x001a2] in <abcd>:0",
            SelfTestReport.ThrowSite(trace)
        );
    }

    [Fact]
    public void ThrowSite_KeepsAPlainFirstFrame()
    {
        Assert.Equal("at Foo.Bar ()", SelfTestReport.ThrowSite("  at Foo.Bar ()\n  at Baz.Qux ()"));
        Assert.Equal("", SelfTestReport.ThrowSite(null));
    }

    [Fact]
    public void CurrentId_NamesTheRunningStep()
    {
        var r = new SelfTestReport();
        Assert.Null(r.CurrentId);
        r.Begin("use.Apple", 0f);
        Assert.Equal("use.Apple", r.CurrentId);
    }

    [Fact]
    public void ModError_FailsAPassingStepWithItsFirstLine()
    {
        var r = new SelfTestReport();
        r.Begin("vr.10", 0f);
        r.ModError("Rig lost its camera\n  at PeakXR.VR.Rig");
        r.ModError("second");
        r.End(true, 1f, "pose ok");

        Assert.False(r.Steps[0].Passed);
        Assert.Equal(1, r.Failed);
        Assert.Equal("vr.10 FAIL 1.00s PeakXR error: Rig lost its camera; pose ok", r.Line(0));
    }

    [Fact]
    public void SkipAfterAModError_IsAFail()
    {
        var r = new SelfTestReport();
        r.Begin("vr.11", 0f);
        r.ModError("boom");
        r.Skip("vr.11", "no wall");

        Assert.False(r.Steps[0].Skipped);
        Assert.False(r.Steps[0].Passed);
        Assert.Equal(1, r.Failed);
        Assert.StartsWith("vr.11 FAIL 0.00s PeakXR error: boom; skipped (no wall)", r.Line(0));
    }

    [Fact]
    public void ModWarning_ShowsInTheLineAndDoesNotFail()
    {
        var r = new SelfTestReport();
        r.Begin("vr.12", 0f);
        r.ModWarning("slow path\nmore");
        r.ModWarning("again");
        r.End(true, 2f, "ok");

        Assert.True(r.Steps[0].Passed);
        Assert.Equal("vr.12 PASS 2.00s ok warn: 2 (slow path)", r.Line(0));
        Assert.Equal(2, r.ModWarnings);
        Assert.Equal(0, r.StrayModWarnings);
    }

    [Fact]
    public void ModLinesBetweenSteps_CountAsStrayAndChangeNoStep()
    {
        var r = new SelfTestReport();
        r.ModError("before\nstack");
        r.ModWarning("w0");
        r.Begin("a", 0f);
        r.End(true, 1f, null);
        r.ModError("after");

        Assert.True(r.Steps[0].Passed);
        Assert.Equal("a PASS 1.00s", r.Line(0));
        Assert.Equal(2, r.StrayModErrors);
        Assert.Equal(1, r.StrayModWarnings);
        Assert.Equal(
            "mod-warnings: 1, mod-errors-between-steps: 2 (before any step: before), "
                + "exceptions-between-steps: 0, errors-between-steps: 0",
            r.SummaryModLine()
        );
    }

    [Fact]
    public void SummaryModLine_WithNothingStray_HasNoFirstLine()
    {
        Assert.Equal(
            "mod-warnings: 0, mod-errors-between-steps: 0, exceptions-between-steps: 0, errors-between-steps: 0",
            new SelfTestReport().SummaryModLine()
        );
    }

    static void Ended(SelfTestReport r, string id, bool passed, string note)
    {
        r.Begin(id, 0f);
        r.End(passed, 1f, note);
    }

    [Fact]
    public void Totals_SplitsSkipsAndCountsPartialPasses()
    {
        var r = new SelfTestReport();
        Ended(r, "a", true, "ok");
        Ended(
            r,
            "b",
            true,
            "TooSoon not tested: PointPinger.coolDown 0.50 s, a second ping at once goes out"
        );
        Ended(r, "c", false, "timeout");
        r.Skip("d", "Interaction.ReleaseToDrop off");
        r.Skip("e", "VR not active");
        r.Skip("f", SelfTestReport.CouldNotSetUp("no reachable spot behind the host"));

        Assert.Equal(
            "2 pass, 1 fail, 3 skip (2 not applicable, 1 could not set up), 1 partial pass",
            r.Totals()
        );
    }

    [Fact]
    public void Totals_AFailedStepIsNeverPartial_AndASkipAfterAPeakXRExceptionIsAFail()
    {
        var r = new SelfTestReport();
        Ended(r, "a", false, "hand over hand not tested");
        r.Begin("b", 0f);
        r.Exception("NullReferenceException: boom\n  at PeakXR.Foo.Bar ()");
        r.Skip("b", SelfTestReport.CouldNotSetUp("no host"));

        Assert.Equal(
            "0 pass, 2 fail, 0 skip (0 not applicable, 0 could not set up), 0 partial pass",
            r.Totals()
        );
    }

    [Fact]
    public void Totals_AFocusLossAppendKeepsTheBucket()
    {
        var r = new SelfTestReport();
        r.Skip("a", SelfTestReport.CouldNotSetUp("no host") + "; runtime focus lost (x)");
        r.Skip("b", "Interaction.X off; runtime focus lost (x)");

        Assert.Equal(
            "0 pass, 0 fail, 2 skip (1 not applicable, 1 could not set up), 0 partial pass",
            r.Totals()
        );
    }

    [Fact]
    public void CouldNotSetUp_PrefixesOnce()
    {
        var once = SelfTestReport.CouldNotSetUp("no host");

        Assert.Equal("could not set up: no host", once);
        Assert.Equal(once, SelfTestReport.CouldNotSetUp(once));
    }

    [Theory]
    [InlineData("hand over hand not tried (the first pull ended the climb)", true)]
    [InlineData("refusal not checked (UI.ActionHints off)", true)]
    [InlineData("case opened; sunk-in grip skipped: the low grip's hold opened the case", true)]
    [InlineData("NOT TESTED", true)]
    [InlineData("feeding started with the trigger up", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsPartial_ReadsThePhaseWords(string note, bool partial) =>
        Assert.Equal(partial, SelfTestReport.IsPartial(note));

    [Fact]
    public void Skipped_IsStepsLessPassedAndFailed()
    {
        var r = new SelfTestReport();
        Ended(r, "a", true, null);
        Ended(r, "b", false, null);
        r.Skip("c", "VR not active");
        r.Skip("d", SelfTestReport.CouldNotSetUp("no host"));

        Assert.Equal(2, r.Skipped);
    }

    [Fact]
    public void CurrentProblemsCountsEachModExceptionAndKeepsTheLast()
    {
        var r = new SelfTestReport();
        r.Begin("set.Comfort", 0f);
        Assert.Equal(0, r.CurrentProblems);
        Assert.Null(r.CurrentLastProblem);

        r.Exception(
            "NullReferenceException: first\n  at PeakXR.Comfort.A ()",
            "  at PeakXR.Comfort.A ()"
        );
        r.Exception(
            "InvalidOperationException: second\n  at PeakXR.Comfort.B ()",
            "  at PeakXR.Comfort.B ()"
        );
        Assert.Equal(2, r.CurrentProblems);
        Assert.Equal("InvalidOperationException: second", r.CurrentLastProblem);
    }

    [Fact]
    public void CurrentProblemsIgnoresVanillaExceptionsAndCountsModErrors()
    {
        var r = new SelfTestReport();
        r.Begin("set.UI", 0f);
        r.Exception("NullReferenceException: game", "  at ItemOptimizer.Update ()");
        Assert.Equal(0, r.CurrentProblems);

        r.ModError("[ui] one");
        r.ModError("[ui] two\nmore");
        Assert.Equal(2, r.CurrentProblems);
        Assert.Equal("[ui] two", r.CurrentLastProblem);
    }

    [Fact]
    public void CurrentProblemsReadZeroBetweenSteps()
    {
        var r = new SelfTestReport();
        r.Begin("a", 0f);
        r.ModError("boom");
        r.End(true, 1f, null);
        r.ModError("stray");
        Assert.Equal(0, r.CurrentProblems);
        Assert.Null(r.CurrentLastProblem);

        r.Begin("b", 1f);
        Assert.Equal(0, r.CurrentProblems);
        Assert.Null(r.CurrentLastProblem);
    }
}
