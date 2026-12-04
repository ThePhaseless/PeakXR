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

public class HoldSweepThroughPalmTests
{
    // The Passport's drawn box at game size, its game Hand_R (the wrist) and the fist the run before #286 drew.
    static readonly Vector3 Lo = new(-0.141f, -0.193f, -0.018f);
    static readonly Vector3 Hi = new(0.141f, 0.193f, 0.018f);
    static readonly Vector3 HandR = new(0.203f, -0.184f, -0.093f);
    static readonly Vector3 DrawnFist = new(0.200f, -0.181f, -0.023f);

    // A 0.02 m slab for the slot and reach cases.
    static readonly Vector3 SlabLo = new(-0.1f, -0.15f, -0.01f);
    static readonly Vector3 SlabHi = new(0.1f, 0.15f, 0.01f);

    /// <summary>The rule on a hold and on its x-mirror (the left hand), which must agree; returns the right one's
    /// distance outside.</summary>
    static float Through(
        bool expected,
        Vector3 lo,
        Vector3 hi,
        Vector3 wrist,
        Vector3 fist,
        float drawnScale,
        float handFactor = 1f
    )
    {
        var m = new Vector3(-1f, 1f, 1f);
        Assert.Equal(
            expected,
            HoldSweep.ThroughPalm(lo, hi, wrist, fist, drawnScale, handFactor, out float outside)
        );
        Assert.Equal(
            expected,
            HoldSweep.ThroughPalm(
                lo,
                hi,
                wrist * m,
                fist * m,
                drawnScale,
                handFactor,
                out float mirrored
            )
        );
        Assert.Equal(outside, mirrored, 1e-6f);
        return outside;
    }

    [Fact]
    public void ThroughPalm_ThePassportShrunkAboutTheWrist_Fails()
    {
        // #286: shrunk x0.415 about Hand_R, the cover lies between the wrist and the fist, 0.024 m (drawn) beside its
        // edge and 0.032 m from the fist.
        var fist = HandR + (DrawnFist - HandR) / 0.415f;
        TestUtil.Near(0.024f, Through(true, Lo, Hi, HandR, fist, 0.415f), 0.002f);
    }

    [Fact]
    public void ThroughPalm_TheGamesOwnPassportHold_Passes() =>
        Through(false, Lo, Hi, HandR, DrawnFist, 1f);

    [Theory]
    [InlineData(-0.01f, false)]
    [InlineData(0f, false)]
    [InlineData(0.01f, false)]
    [InlineData(0.021f, true)]
    public void ThroughPalm_ThePassportByItsEdge_PassesWithinTheSlot(float dz, bool expected)
    {
        // The fixed hold: the fist on the right edge's middle, the wrist 0.07 m (drawn) in front of it. It holds until
        // the drawn fist drifts the whole slot behind the cover.
        var fist = new Vector3(0.141f, 0f, dz / 0.415f);
        var wrist = fist + new Vector3(0.003f, 0f, -0.07f) / 0.415f;
        Through(expected, Lo, Hi, wrist, fist, 0.415f);
    }

    [Fact]
    public void ThroughPalm_NotThin_IsNotJudged() =>
        Assert.True(
            float.IsNaN(
                Through(
                    false,
                    new Vector3(-0.05f),
                    new Vector3(0.05f),
                    new Vector3(0f, 0f, -0.07f),
                    new Vector3(0f, 0f, 0.07f),
                    1f
                )
            )
        );

    [Fact]
    public void ThroughPalm_WristInsideTheItem_Fails() =>
        Assert.True(
            float.IsNaN(Through(true, Lo, Hi, Vector3.Zero, new Vector3(0f, 0f, 0.2f), 1f))
        );

    [Fact]
    public void ThroughPalm_CrossingWithinTheSlot_Passes() =>
        Through(false, SlabLo, SlabHi, new(0.05f, 0f, -0.07f), new(0.05f, 0f, 0.015f), 1f);

    [Fact]
    public void ThroughPalm_CrossingPastTheSlot_Fails() =>
        Assert.Equal(
            0f,
            Through(true, SlabLo, SlabHi, new(0.05f, 0f, -0.07f), new(0.05f, 0f, 0.025f), 1f)
        );

    [Fact]
    public void ThroughPalm_CrossingBeyondThePalmsReach_Passes() =>
        TestUtil.Near(
            0.1f,
            Through(false, SlabLo, SlabHi, new(0.2f, 0f, -0.07f), new(0.2f, 0f, 0.05f), 1f),
            1e-5f
        );

    [Fact]
    public void ThroughPalm_NoDrawnBounds_IsNotJudged() =>
        Assert.True(
            float.IsNaN(
                Through(
                    false,
                    Vector3.Zero,
                    Vector3.Zero,
                    new(0f, 0f, -0.07f),
                    new(0f, 0f, 0.07f),
                    1f
                )
            )
        );

    static HoldReading Quiet() =>
        new()
        {
            Gap = 0f,
            GameGap = float.NaN,
            ForearmDepth = float.NaN,
            GameForearmDepth = float.NaN,
            Axis = float.NaN,
            GameAxis = float.NaN,
            PoseError = float.NaN,
            HandLag = float.NaN,
            SecondGap = float.NaN,
            GameSecondGap = float.NaN,
        };

    [Fact]
    public void Judge_ThroughThePalm_Fails()
    {
        var r = Quiet();
        r.ThroughPalm = true;
        r.ThroughPalmOut = 0.024f;
        var v = HoldSweep.Judge(r);
        Assert.Equal(HoldClass.Fail, v.Class);
        Assert.Contains("through the palm", v.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Judge_WristInsideTheItem_SaysSo()
    {
        var r = Quiet();
        r.ThroughPalm = true;
        r.ThroughPalmOut = float.NaN;
        var v = HoldSweep.Judge(r);
        Assert.Equal(HoldClass.Fail, v.Class);
        Assert.Contains("wrist lies inside the item", v.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Judge_ThroughThePalmAsTheGameHoldsIt_IsGame()
    {
        var r = Quiet();
        r.ThroughPalm = true;
        r.GameThroughPalm = true;
        r.ThroughPalmOut = 0.024f;
        Assert.Equal(HoldClass.Game, HoldSweep.Judge(r).Class);
    }

    [Fact]
    public void Judge_DefaultReadingOnTheItem_IsOk()
    {
        var r = default(HoldReading);
        r.Gap = 0f;
        Assert.Equal(HoldClass.Ok, HoldSweep.Judge(r).Class);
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

public class HoldSweepRetimeTests
{
    [Theory]
    [InlineData(1f, 2f, 3f, 2f)]
    [InlineData(9f, 1f, 2f, 2f)]
    [InlineData(4f, 4f, 30f, 4f)]
    public void Median_IsTheMiddleReading(float a, float b, float c, float median) =>
        Assert.Equal(median, HoldSweep.Median(a, b, c));

    [Fact]
    public void RetimedOverBudget_OneStallIsForgiven() =>
        // A one-off stall (a JIT, a preempted frame) among quick readings is not the item's cost.
        Assert.False(HoldSweep.RetimedOverBudget(0.8f, 40f, 1.1f));

    [Fact]
    public void RetimedOverBudget_ASlowItemStaysOver() =>
        Assert.True(HoldSweep.RetimedOverBudget(6f, 7f, 1f));

    [Fact]
    public void RetimedOverBudget_AReadingThatCouldNotBeTakenFails() =>
        Assert.True(HoldSweep.RetimedOverBudget(1f, float.NaN, 1f));
}
