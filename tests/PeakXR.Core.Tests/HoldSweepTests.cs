namespace PeakXR.Core.Tests;

public class HoldSweepTests
{
    static HoldReading Clean() =>
        new()
        {
            Gap = 0.01f,
            GameGap = 0.02f,
            HandOff = 0.005f,
            ForearmDepth = -0.03f,
            GameForearmDepth = -0.03f,
            Axis = float.NaN,
            GameAxis = float.NaN,
            PoseError = 0.01f,
            SecondGap = float.NaN,
            GameSecondGap = float.NaN,
            HandLag = float.NaN,
        };

    [Fact]
    public void Judge_HandOnTheItem_IsOk()
    {
        var v = HoldSweep.Judge(Clean());
        Assert.Equal(HoldClass.Ok, v.Class);
        Assert.Equal("", v.Reason);
    }

    [Fact]
    public void Judge_FistFarFromAnItemTheGameHoldsInHand_Fails()
    {
        var r = Clean();
        r.Gap = 0.15f;
        var v = HoldSweep.Judge(r);
        Assert.Equal(HoldClass.Fail, v.Class);
        Assert.Contains("levitates", v.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Judge_GameHoldsItOffTheHandToo_IsGameNotFail()
    {
        // The Compass: the game's own hand sits 0.139 m off its body.
        var r = Clean();
        r.Gap = 0.12f;
        r.GameGap = 0.139f;
        var v = HoldSweep.Judge(r);
        Assert.Equal(HoldClass.Game, v.Class);
        Assert.Contains("the game's own hold", v.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Judge_FartherThanTheGamesOwnOffHandHold_Fails()
    {
        var r = Clean();
        r.Gap = 0.25f;
        r.GameGap = 0.139f;
        Assert.Equal(HoldClass.Fail, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_JustPastAnOffHandGameHold_IsGameWithinTheSlack()
    {
        // A right hold reads the game's own gap; a millimetre of arm lag must not turn it red.
        var r = Clean();
        r.GameGap = 0.1f;
        r.Gap = 0.1f + HoldSweep.GapSlack - 0.001f;
        Assert.Equal(HoldClass.Game, HoldSweep.Judge(r).Class);
        r.Gap = 0.1f + HoldSweep.GapSlack + 0.001f;
        Assert.Equal(HoldClass.Fail, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_NoPoseTarget_IsJudgedByTheOtherClauses()
    {
        // The game's own weld carries the item (BingBong): there is no controller pose to be off.
        var r = Clean();
        r.PoseError = float.NaN;
        Assert.Equal(HoldClass.Ok, HoldSweep.Judge(r).Class);
        r.HandOff = HoldSweep.MaxHandOff + 0.01f;
        Assert.Equal(HoldClass.Fail, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_RagdollHandFarOffItsController_FailsLedByCtrl()
    {
        // #230: a weld made while the item was still on its way left the hand 0.8-1 m off.
        var r = Clean();
        r.HandLag = 0.3f;
        var v = HoldSweep.Judge(r);
        Assert.Equal(HoldClass.Fail, v.Class);
        Assert.Contains("off its controller", v.Reason, StringComparison.Ordinal);
        Assert.Equal("ctrl", v.Lead);
    }

    [Fact]
    public void Judge_NoHandLagReading_ChangesNothing()
    {
        var r = Clean();
        r.HandLag = float.NaN;
        var v = HoldSweep.Judge(r);
        var clean = HoldSweep.Judge(Clean() with { HandLag = 0f });
        Assert.Equal(clean.Class, v.Class);
        Assert.Equal(clean.Reason, v.Reason);
        Assert.Equal(clean.Score, v.Score);
        Assert.Equal(clean.Lead, v.Lead);
    }

    [Fact]
    public void Judge_HandLagWithinTheWeldGate_IsOk()
    {
        var r = Clean();
        r.HandLag = 0.15f;
        Assert.Equal(HoldClass.Ok, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_Lead_NamesTheClauseThatScored()
    {
        var r = Clean();
        r.Gap = 0.12f;
        r.GameGap = 0.13f;
        Assert.Equal("gap", HoldSweep.Judge(r).Lead);
        r.ForearmDepth = 0.1f;
        r.GameForearmDepth = 0.1f;
        Assert.Equal("forearm", HoldSweep.Judge(r).Lead);
    }

    [Fact]
    public void Judge_NoGameBaseline_UsesTheFistRadius()
    {
        var r = Clean();
        r.GameGap = float.NaN;
        r.Gap = ArmPoseJudge.MaxItemGap - 0.001f;
        Assert.Equal(HoldClass.Ok, HoldSweep.Judge(r).Class);
        r.Gap = ArmPoseJudge.MaxItemGap + 0.001f;
        Assert.Equal(HoldClass.Fail, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_NoColliderToMeasure_Fails()
    {
        var r = Clean();
        r.Gap = float.PositiveInfinity;
        Assert.Equal(HoldClass.Fail, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_HandOffItsGrip_Fails()
    {
        var r = Clean();
        r.HandOff = HoldSweep.MaxHandOff + 0.01f;
        var v = HoldSweep.Judge(r);
        Assert.Equal(HoldClass.Fail, v.Class);
        Assert.Contains("hand off its grip", v.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Judge_ItemSunkIntoTheForearm_Fails()
    {
        var r = Clean();
        r.ForearmDepth = ArmPoseJudge.MaxDepth + 0.01f;
        var v = HoldSweep.Judge(r);
        Assert.Equal(HoldClass.Fail, v.Class);
        Assert.Contains("forearm", v.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Judge_ForearmAsDeepAsTheGamesOwnHold_IsGame()
    {
        // The game's props are big and the scout's forearm 0.1 m thick: an apple held at the fist overlaps it.
        var r = Clean();
        r.GameForearmDepth = 0.05f;
        r.ForearmDepth = 0.055f;
        var v = HoldSweep.Judge(r);
        Assert.Equal(HoldClass.Game, v.Class);
        Assert.Contains("forearm", v.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Judge_ForearmDeeperThanTheGamesOwnHold_Fails()
    {
        var r = Clean();
        r.GameForearmDepth = 0.03f;
        r.ForearmDepth = 0.03f + ArmPoseJudge.MaxDepth + 0.01f;
        Assert.Equal(HoldClass.Fail, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_ItemOffItsControllerPose_Fails()
    {
        var r = Clean();
        r.PoseError = HoldSweep.MaxPoseError + 0.01f;
        Assert.Equal(HoldClass.Fail, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_AxisTurnedAcrossTheFistPastTheGames_Fails()
    {
        var r = Clean();
        r.GameAxis = 10f;
        r.Axis = 60f;
        var v = HoldSweep.Judge(r);
        Assert.Equal(HoldClass.Fail, v.Class);
        Assert.Contains("across the fist", v.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Judge_AxisAcrossTheFistAsTheGameAuthoredIt_IsGame()
    {
        var r = Clean();
        r.GameAxis = 70f;
        r.Axis = 72f;
        Assert.Equal(HoldClass.Game, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_AxisWithinTheGripsSlack_IsOk()
    {
        var r = Clean();
        r.GameAxis = 5f;
        r.Axis = HoldSweep.MaxAxisDegrees - 1f;
        Assert.Equal(HoldClass.Ok, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_SecondGripOffTheItem_Fails()
    {
        var r = Clean();
        r.SecondGap = 0.2f;
        r.GameSecondGap = 0.01f;
        var v = HoldSweep.Judge(r);
        Assert.Equal(HoldClass.Fail, v.Class);
        Assert.Contains("second grip", v.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Judge_SecondGripTheGameAlsoHoldsOff_IsGame()
    {
        // RitualDagger: the game's own Hand_L is 0.35 m off the dagger.
        var r = Clean();
        r.SecondGap = 0.3f;
        r.GameSecondGap = 0.35f;
        Assert.Equal(HoldClass.Game, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_TwoFailures_NamesBoth()
    {
        var r = Clean();
        r.Gap = 0.3f;
        r.HandOff = 0.2f;
        var v = HoldSweep.Judge(r);
        Assert.Contains("levitates", v.Reason, StringComparison.Ordinal);
        Assert.Contains("hand off its grip", v.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Judge_Score_RanksAGameExceptionByItsAbsoluteGap()
    {
        var near = Clean();
        var far = Clean();
        far.Gap = 0.3f;
        far.GameGap = 0.35f;
        var vFar = HoldSweep.Judge(far);
        Assert.Equal(HoldClass.Game, vFar.Class);
        Assert.True(vFar.Score > HoldSweep.Judge(near).Score);
        TestUtil.Near(0.3f / ArmPoseJudge.MaxItemGap, vFar.Score, 1e-4f);
    }

    [Fact]
    public void StickAxis_LongItem_ReturnsItsLongestSide()
    {
        var axis = HoldSweep.StickAxis(new Vector3(0.05f, 0.9f, 0.08f));
        TestUtil.Near(1f, MathF.Abs(axis.Y), 1e-5f);
        TestUtil.Near(0f, axis.X, 1e-5f);
    }

    [Fact]
    public void StickAxis_RoundItem_HasNone()
    {
        Assert.Equal(Vector3.Zero, HoldSweep.StickAxis(new Vector3(0.3f, 0.4f, 0.35f)));
    }

    [Fact]
    public void LineAngle_IgnoresDirection()
    {
        TestUtil.Near(0f, HoldSweep.LineAngle(Vector3.UnitZ, -Vector3.UnitZ), 1e-3f);
        TestUtil.Near(90f, HoldSweep.LineAngle(Vector3.UnitZ, Vector3.UnitX), 1e-3f);
        TestUtil.Near(45f, HoldSweep.LineAngle(Vector3.UnitZ, new Vector3(1f, 0f, -1f)), 1e-3f);
    }
}

public class HoldSweepMirrorTests
{
    static HoldReading Hold(float gap, float depth, float wrist) =>
        new()
        {
            Gap = gap,
            ForearmDepth = depth,
            Wrist = wrist,
        };

    [Fact]
    public void Unlike_LeftMirrorsRight_IsNull() =>
        Assert.Null(HoldSweep.Unlike(Hold(0.008f, 0.077f, 0f), Hold(0.012f, 0.070f, 0.01f)));

    [Fact]
    public void Unlike_RitualDaggerLeftOffItsBlade_NamesGapDepthAndWrist()
    {
        // vr.504 on 3.1.0: the left hold's fist 0.029 off against 0.008, the blade clear of the forearm (0.001
        // against 0.077) and the wrist 0.063 off it.
        string why = HoldSweep.Unlike(Hold(0.008f, 0.077f, 0f), Hold(0.029f, 0.001f, 0.063f));
        Assert.NotNull(why);
        Assert.Contains("fist", why, StringComparison.Ordinal);
        Assert.Contains("wrist", why, StringComparison.Ordinal);
        // A forearm clearer than the right one is no defect: only a deeper one fails.
        Assert.DoesNotContain("forearm", why, StringComparison.Ordinal);
    }

    [Fact]
    public void Unlike_LeftForearmDeeper_Fails_ClearerDoesNot()
    {
        Assert.Contains(
            "forearm",
            HoldSweep.Unlike(Hold(0.01f, 0.019f, 0.05f), Hold(0.01f, 0.061f, 0.05f)),
            StringComparison.Ordinal
        );
        Assert.Null(HoldSweep.Unlike(Hold(0.01f, 0.046f, 0.05f), Hold(0.01f, 0.008f, 0.05f)));
    }

    [Fact]
    public void Unlike_LeftNearerTheItemThanRight_IsStillUnlike() =>
        // The Torch: the left fist 0.007 off, the right 0.045. Nearer is not a mirror either.
        Assert.NotNull(
            HoldSweep.Unlike(Hold(0.045f, -0.041f, 0.1f), Hold(0.007f, -0.017f, 0.075f))
        );

    [Fact]
    public void Unlike_NotMeasured_IsNull() =>
        Assert.Null(
            HoldSweep.Unlike(Hold(float.NaN, float.NaN, float.NaN), Hold(0.2f, 0.2f, 0.2f))
        );

    [Fact]
    public void Unlike_OneSideClear_TheOtherFarIn_IsUnlike() =>
        // Depths below zero are clearance: a right arm 0.05 clear and a left one 0.01 in differ by 0.06.
        Assert.NotNull(HoldSweep.Unlike(Hold(0.01f, -0.05f, 0.05f), Hold(0.01f, 0.01f, 0.05f)));
}

public class HoldSweepKnownLeftTests
{
    static HoldReading Hold(float depth, float gap = 0.03f) =>
        new()
        {
            Gap = gap,
            GameGap = 0.03f,
            HandOff = 0f,
            ForearmDepth = depth,
            GameForearmDepth = 0.02f,
            Axis = float.NaN,
            GameAxis = float.NaN,
            PoseError = 0.01f,
            SecondGap = float.NaN,
            GameSecondGap = float.NaN,
            HandLag = float.NaN,
            Wrist = 0.05f,
            Facing = float.NaN,
        };

    [Theory]
    [InlineData("C_Knight B")]
    [InlineData("C_Knight W")]
    [InlineData("C_Knight Variant")]
    public void TheKnights_AreBoundedOnTheForearmOnly(string item)
    {
        var known = HoldSweep.KnownLeft(item);
        Assert.NotNull(known);
        Assert.False(string.IsNullOrEmpty(known.Value.Reason));
        Assert.InRange(known.Value.MaxDepth, 0.06f, 0.08f);
    }

    [Fact]
    public void AnyOtherItem_IsJudged()
    {
        Assert.Null(HoldSweep.KnownLeft("RitualDagger"));
        Assert.Null(HoldSweep.KnownLeft("Amulet_Clone"));
    }

    [Fact]
    public void Exempt_ForgivesTheForearmUpToItsBound()
    {
        var right = Hold(0.019f);
        var left = HoldSweep.Exempt(right, Hold(0.061f), 0.07f);
        Assert.NotEqual(HoldClass.Fail, HoldSweep.Judge(left).Class);
        Assert.Null(HoldSweep.Unlike(right, left));
    }

    [Fact]
    public void Exempt_PastItsBound_StillFails()
    {
        var right = Hold(0.019f);
        var left = HoldSweep.Exempt(right, Hold(0.09f), 0.07f);
        Assert.Equal(HoldClass.Fail, HoldSweep.Judge(left).Class);
    }

    [Fact]
    public void Exempt_KeepsEveryOtherClause()
    {
        var right = Hold(0.019f);
        var left = HoldSweep.Exempt(right, Hold(0.061f, gap: 0.2f), 0.07f);
        Assert.Equal(HoldClass.Fail, HoldSweep.Judge(left).Class);
    }

    [Fact]
    public void Stale_WhenTheListedItemNoLongerDiffers()
    {
        Assert.True(HoldSweep.Stale(Hold(0.019f), Hold(0.03f)));
        Assert.False(HoldSweep.Stale(Hold(0.019f), Hold(0.061f)));
    }
}

public class HoldSweepFacingTests
{
    [Fact]
    public void Unlike_AFrontShownInTheRightHand_AndItsProfileInTheLeft()
    {
        // Amulet_Clone on a leaning plane (review sheets, #254): the round face to the eyes in the right hand, its
        // profile in the left.
        var right = new HoldReading
        {
            Gap = 0.006f,
            ForearmDepth = 0.046f,
            Wrist = 0.009f,
            Facing = 0.9f,
        };
        var left = new HoldReading
        {
            Gap = 0.006f,
            ForearmDepth = 0.046f,
            Wrist = 0.009f,
            Facing = 0.1f,
        };
        Assert.Contains("side", HoldSweep.Unlike(right, left), StringComparison.Ordinal);
    }

    [Fact]
    public void Unlike_NoFront_ComparesNoFacing()
    {
        var right = new HoldReading { Facing = float.NaN };
        var left = new HoldReading { Facing = float.NaN };
        Assert.Null(HoldSweep.Unlike(right, left));
    }
}

public class HoldSweepFitBudgetTests
{
    [Fact]
    public void FitBudget_IsTheCommonBudget_ForAnItemWithNoException() =>
        Assert.Equal(HoldSweep.FitBudgetMs, HoldSweep.FitBudget("Apple"));

    [Theory]
    [InlineData("FireWood")]
    [InlineData("FireWood(Clone)")]
    public void FitBudget_GivesALongStickItsMeasuredException(string name)
    {
        float budget = HoldSweep.FitBudget(name);
        Assert.True(budget > HoldSweep.FitBudgetMs);
        // The exception is the measured worst plus headroom, not a blank cheque.
        Assert.True(budget <= 3f * HoldSweep.FitBudgetMs);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void FitBudget_AMissingName_GetsTheCommonBudget(string name) =>
        Assert.Equal(HoldSweep.FitBudgetMs, HoldSweep.FitBudget(name));
}

public class GripCellTests
{
    [Fact]
    public void Cell_RoundsEachAxisToItsStep()
    {
        Assert.Equal((1, -2, 0), GripAlong.Cell(new Vector3(0.011f, -0.019f, 0.004f), 0.01f));
        Assert.Equal((0, 0, 0), GripAlong.Cell(Vector3.Zero, 0.01f));
    }

    [Fact]
    public void Cell_PointsInOneCellShareIt() =>
        Assert.Equal(
            GripAlong.Cell(new Vector3(0.101f, 0.2f, -0.3f), 0.01f),
            GripAlong.Cell(new Vector3(0.099f, 0.2004f, -0.3003f), 0.01f)
        );
}
