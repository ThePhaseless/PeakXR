namespace PeakXR.Core.Tests;

/// <summary>The arms move the mass centre the view rides, not the body: neither the view nor the stance may follow them
/// (#318, #368), whether the trunk stays under a reach or gives way to it. Mirrors RigDriver's chain: the root less <see cref="ArmsShift"/>, the view hold, the absorb, and the debt
/// against the trunk's eyes.</summary>
public class ArmsStanceTests
{
    const float Dt = 1f / 72f;
    const float Eyes = 0.29f;

    sealed class Rig
    {
        public Vector3 Trunk;
        public Vector3 Reach;
        public float Heading;

        /// <summary>The absorb takes the root's travel (PeakXR's own motion).</summary>
        public bool Own;
        public string Why;

        /// <summary>The game put the pose on its animation this frame: the arms jump, the trunk stands.</summary>
        public bool Snapped;

        /// <summary>Only this much of this frame's reach change came with no pull (an item's mass joining at the weld),
        /// as RigDriver passes <c>welded</c>.</summary>
        public Vector3? Jump;

        readonly ViewHold _hold = new();
        readonly ArmsShift _arms = new();
        Vector3 _goal;
        Vector3 _root;
        Vector3 _anchor;
        Vector3 _room;

        Vector3 TrunkEyes => Trunk + RigMath.RotateYaw(Heading, new Vector3(0f, 0f, Eyes));

        public Vector3 View => _anchor + _room;

        public void Place()
        {
            _hold.Reset();
            _arms.Drop();
            Aim();
            _anchor = _goal;
            _room = TrunkEyes - _goal;
        }

        public void Run(float seconds, Action<float> move)
        {
            int n = (int)MathF.Round(seconds / Dt);
            for (int i = 1; i <= n; i++)
            {
                move((float)i / n);
                Aim();
                var before = _anchor;
                _anchor = ViewHoldGate.CarriesThrough(Why)
                    ? _hold.Lean(_goal, Reach)
                    : _hold.Update(_goal, Reach, Why == null, Dt);
                if (Own)
                    _room -= _anchor - before;
            }
        }

        void Aim()
        {
            var root = Trunk + Reach;
            var travel = root - _root;
            _root = root;
            var off = _arms.Step(
                new Vector2(Reach.X, Reach.Z),
                Heading,
                Why is null or ViewHoldGate.LeanReason ? new Vector2(travel.X, travel.Z) : null,
                Dt,
                Snapped ? _arms.Moved(new Vector2(Reach.X, Reach.Z), Heading)
                    : Jump is { } jump ? new Vector2(jump.X, jump.Z)
                    : Vector2.Zero
            );
            Snapped = false;
            Jump = null;
            // RigDriver.RigidShift.
            var shift = new Vector3(-_arms.Rigid.X, 0f, -_arms.Rigid.Y);
            _anchor += shift;
            _room -= shift;
            _hold.Shift(shift);
            _goal = root - new Vector3(off.X, 0f, off.Y);
        }

        /// <summary>The debt as RigDriver reads it: against the eyes over the root less the reach it counts with.</summary>
        public float Debt =>
            (
                View
                - (_anchor - _goal)
                - (TrunkEyes + Reach - new Vector3(_arms.Used.X, 0f, _arms.Used.Y))
            ).Length();

        /// <summary>The view off the drawn eyes.</summary>
        public float Gap => (View - TrunkEyes).Length();

        /// <summary>How far the view stands off the trunk's eyes for the arms' sake (<see cref="ArmsShift.Gap"/>).</summary>
        public float ArmsGap => _arms.Gap.Length();

        /// <summary>How far the body may stand off the held view before the view is carried (<see cref="ViewHold.Band"/>).</summary>
        public float HoldBand => _hold.Band;
    }

    static readonly Vector3 Ahead = new(0f, 0f, 0.05f);
    static readonly Vector3 Behind = new(0.02f, 0f, -0.03f);

    static Rig Standing()
    {
        var rig = new Rig { Reach = Ahead };
        rig.Place();
        rig.Run(1f, _ => { });
        return rig;
    }

    static void Arms(Rig rig, Vector3 to)
    {
        var from = rig.Reach;
        rig.Run(0.5f, k => rig.Reach = Vector3.Lerp(from, to, k));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData(ViewHoldGate.LeanReason, true)]
    public void ArmsOverAStillBody_OweNothing_AndLeaveTheViewOnTheEyes(string why, bool own)
    {
        var rig = Standing();
        rig.Why = why;
        rig.Own = own;
        Arms(rig, Behind);
        Assert.InRange(rig.Debt, 0f, 1e-3f);
        Assert.InRange(rig.Gap, 0f, 1e-3f);
        // vr.500's launches: out while the absorb took it, back while the hold kept it. The debt stayed at 0.05 m.
        rig.Why = null;
        rig.Own = false;
        rig.Run(0.5f, _ => { });
        Arms(rig, Ahead);
        Assert.InRange(rig.Debt, 0f, 1e-3f);
        Assert.InRange(rig.Gap, 0f, 1e-3f);
    }

    [Theory]
    [InlineData(null, false, 0f)]
    [InlineData(ViewHoldGate.LeanReason, true, 0f)]
    [InlineData(null, false, 0.3f)]
    [InlineData(ViewHoldGate.LeanReason, true, 0.3f)]
    public void ArmsThatPushTheTrunkBack_MoveNoView_AndOweNothing(string why, bool own, float gone)
    {
        // The body hold pins the mass centre, and slippery feet let most of a reach out on the trunk: a view and belt on
        // the trunk went 0.040-0.048 m with it (vr.45c-pack-60/-120), and a 180 left 0.133 m of debt (vr.310-far-180).
        var rig = Standing();
        rig.Why = why;
        rig.Own = own;
        var view = rig.View;
        foreach (var to in new[] { Behind, Ahead, Behind })
        {
            var (trunk, from) = (rig.Trunk, rig.Reach);
            rig.Run(
                0.5f,
                k =>
                {
                    rig.Reach = Vector3.Lerp(from, to, k);
                    rig.Trunk = trunk - (1f - gone) * (rig.Reach - from);
                    Assert.InRange(rig.Debt, 0f, 1e-3f);
                }
            );
            Assert.InRange(Vector3.Distance(view, rig.View), 0f, 1e-3f);
        }
        Assert.InRange(rig.Debt, 0f, 1e-3f);
    }

    [Theory]
    [InlineData(0.04f, 0f)]
    [InlineData(0.07f, 0f)]
    [InlineData(0.07f, 0.011f)]
    public void AMassCentreThatArrivesLate_LeavesNoGap_HoweverOftenTheArmsGo(float by, float sway)
    {
        // Over gripping feet the trunk gives way at first, and the mass centre follows the hand within a second (a 0.04 m
        // reach: 0.019 m as the hand stops, all of it 1 s later). Arms raised slowly and lowered fast must not add it up.
        var rig = Standing();
        rig.Own = true;
        rig.Why = ViewHoldGate.LeanReason;
        var start = rig.Trunk + rig.Reach;
        var view = rig.View;
        float gone = 0f,
            t = 0f;
        void Reach(float seconds, float from, float to) =>
            rig.Run(
                seconds,
                k =>
                {
                    float at = from + (to - from) * MathF.Min(k * 2.5f, 1f);
                    gone += (at - gone) * (1f - MathF.Exp(-Dt / 0.27f));
                    t += Dt;
                    rig.Reach = Ahead + new Vector3(0f, 0f, at);
                    rig.Trunk =
                        start
                        + new Vector3(0f, 0f, gone + sway * MathF.Sin(0.5f * MathF.PI * t))
                        - rig.Reach;
                }
            );
        for (int round = 0; round < 12; round++)
        {
            Reach(2.5f, 0f, by);
            Reach(0.6f, by, 0f);
            rig.Run(2f, _ => { });
            Reach(1.5f, 0f, 0f);
        }
        Assert.InRange(Vector3.Distance(view, rig.View), 0f, 1e-3f);
        Assert.InRange(rig.Gap, 0f, 2e-3f + sway);
        Assert.InRange(rig.Debt, 0f, 2e-3f + sway);
    }

    [Fact]
    public void ATrunkPushedAwayPullAfterPull_IsOwedPastAStep()
    {
        // Out over slippery feet, back over gripping ones: the trunk goes 0.05 m each time, for real.
        var rig = Standing();
        rig.Own = true;
        rig.Why = ViewHoldGate.LeanReason;
        var view = rig.View;
        for (int round = 0; round < 8; round++)
        {
            var trunk = rig.Trunk;
            rig.Run(
                0.5f,
                k =>
                {
                    rig.Reach = Ahead + new Vector3(0f, 0f, 0.05f * k);
                    rig.Trunk = trunk - new Vector3(0f, 0f, 0.05f * k);
                }
            );
            Arms(rig, Ahead);
        }
        Assert.InRange(Vector3.Distance(view, rig.View), 0f, 1e-3f);
        TestUtil.Near(0.4f, rig.Gap, 1e-3f);
        TestUtil.Near(0.4f - ArmsShift.StandMost, rig.Debt, 1e-3f);
    }

    [Fact]
    public void ArmsSwungInAWalk_HardlyRockTheView_AndOweNothing()
    {
        // Nothing but the walk moves the mass centre, so the trunk swings back under two arms swung together by 0.027 m
        // each way; a view borne by the trunk rocked with it.
        var rig = Standing();
        rig.Why = "moving";
        rig.Run(2f, k => rig.Trunk = new Vector3(4f * k, 0f, 0f));
        var view = rig.View;
        var trunk = rig.Trunk;
        float debt = rig.Debt;
        for (int i = 1; i <= 144; i++)
        {
            float t = i * Dt;
            var swing = new Vector3(0f, 0f, 0.027f * MathF.Sin(2f * MathF.PI * t));
            rig.Run(
                Dt,
                _ =>
                {
                    rig.Reach = Ahead + swing;
                    rig.Trunk = trunk + new Vector3(2f * t, 0f, 0f) - swing;
                }
            );
            // 0.054 m of trunk each swing: it would pass the follow at 0.6.
            TestUtil.Near(0f, rig.View.Z - view.Z, 0.005f);
            TestUtil.Near(debt, rig.Debt, 2e-3f);
        }
    }

    /// <summary>Arms raised by <paramref name="by"/> over a standing body, lowered in a walk of
    /// <paramref name="walk"/> s: the trunk stays under the first and swings back under the second.</summary>
    static void Round(Rig rig, float by, float walk)
    {
        var up = Ahead + new Vector3(0f, 0f, by);
        rig.Why = null;
        Arms(rig, up);
        rig.Run(1f, _ => { });
        rig.Why = "body";
        var start = rig.Trunk + rig.Reach;
        rig.Run(
            walk,
            k =>
            {
                rig.Reach = Vector3.Lerp(up, Ahead, MathF.Min(k * walk / 0.3f, 1f));
                rig.Trunk = start + new Vector3(2f * walk * k, 0f, 0f) - rig.Reach;
            }
        );
        rig.Why = null;
        rig.Run(1f, _ => { });
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(1f)]
    [InlineData(2.5f)]
    [InlineData(5f)]
    public void ArmsRaisedStandingAndLoweredWalking_NeverAddUp(float walk)
    {
        var rig = Standing();
        float tenth = 0f;
        for (int round = 1; round <= 20; round++)
        {
            Round(rig, 0.036f, walk);
            if (round == 10)
                tenth = rig.Gap;
            // What the view still owes is its own, for the next walk: the body never bends or steps for it.
            Assert.InRange(rig.Debt, 0f, 1e-3f);
            Assert.InRange(rig.Gap, 0f, 0.06f);
        }
        TestUtil.Near(tenth, rig.Gap, 1e-3f);
    }

    [Fact]
    public void AStop_MovesNoView_AndTheNextWalkPaysWhatIsLeft()
    {
        var rig = Standing();
        Round(rig, 0.07f, 0.5f);
        var view = rig.View;
        float left = rig.Gap;
        rig.Run(10f, _ => { });
        Assert.InRange(Vector3.Distance(view, rig.View), 0f, 1e-3f);
        Assert.True(left > 0.02f, $"{left}");
        rig.Why = "body";
        var last = rig.View - rig.Trunk;
        for (int i = 0; i < 72 * 10; i++)
        {
            rig.Run(Dt, _ => rig.Trunk += new Vector3(2f * Dt, 0f, 0f));
            // No faster than 0.1 m/s beside a 2 m/s walk.
            Assert.InRange(MathF.Abs((rig.View - rig.Trunk - last).Z), 0f, 0.1f * Dt);
            last = rig.View - rig.Trunk;
        }
        Assert.InRange(MathF.Abs(last.Z - Eyes), 0f, 3e-3f);
    }

    [Theory]
    [InlineData(0.022f)]
    [InlineData(0.083f)]
    public void AnItemTakenInAWalk_JoltsNoView(float jump)
    {
        // The equip snaps the pose onto the animation: the arms and the item jump, the trunk keeps its course. Counted as a
        // recoil, the view lurched 0.019-0.073 m (the give's jumps read by #299).
        var rig = Standing();
        rig.Why = "body";
        rig.Run(1f, k => rig.Trunk = new Vector3(2f * k, 0f, 0f));
        float beside = rig.View.Z;
        rig.Reach += new Vector3(0f, 0f, jump);
        rig.Snapped = true;
        for (int i = 0; i < 144; i++)
        {
            rig.Run(Dt, _ => rig.Trunk += new Vector3(2f * Dt, 0f, 0f));
            TestUtil.Near(beside, rig.View.Z, 1e-3f);
        }
        Assert.InRange(rig.Debt, 0f, 1e-3f);
    }

    /// <summary>A standing body given item after item (vr.504): each equip's snap puts the whole pose on its animation, the
    /// arms ahead and the trunk a little aside, with no pull, and the arms then go back by their own reach. Read as a
    /// standing body's travel, the clamped share took part of each snap for a trunk that gave way: the arms' gap, which
    /// keeps the view off the trunk's eyes, walked to 0.11 m sideways over vr.504's equips and moved every scripted hand
    /// with it (#392). The view hold may still keep a standing view where it was while the trunk lands aside.</summary>
    [Theory]
    [InlineData(0.01f, -0.008f)]
    [InlineData(-0.012f, -0.004f)]
    public void EquipAfterEquipStanding_LeavesTheViewOnTheEyes(float aside, float back)
    {
        var rig = Standing();
        float shift = new Vector2(aside, back).Length();
        for (int i = 0; i < 50; i++)
        {
            var before = rig.View;
            rig.Reach += new Vector3(0f, 0f, 0.03f);
            rig.Trunk += new Vector3(aside, 0f, back);
            rig.Snapped = true;
            rig.Run(Dt, _ => { });
            // The snap's own frame: the view moves no further than the trunk landed, and only once the held view
            // has met its band (the trunk walks one way here, snap after snap; a real snap lands it 0.001-0.018 m).
            Assert.InRange((rig.View - before).Length(), 0f, shift + 1e-3f);
            Arms(rig, Ahead);
            Assert.InRange(rig.ArmsGap, 0f, 1e-3f);
            Assert.InRange((rig.View - before).Length(), 0f, shift + 1e-3f);
            Assert.InRange(rig.Gap, 0f, rig.HoldBand + 1e-3f);
            Assert.InRange(rig.Debt, 0f, 1e-3f);
        }
    }

    /// <summary>The weld's frame passes the item's mass as the jump, and the arms' own reach that frame goes to the gap
    /// of a standing body too, where a standing frame would have shared it with the mass centre's travel: one frame of
    /// a reach, 1-3 mm, never paid back while the body stands (#392). Fails if that grows past a few millimetres.</summary>
    [Fact]
    public void AWeldInAStandingReach_BooksOnlyThatFramesReach()
    {
        var rig = Standing();
        var from = rig.Reach;
        var to = Behind;
        int n = (int)MathF.Round(0.5f / Dt);
        for (int i = 1; i <= n; i++)
        {
            var step = (to - from) / n;
            rig.Reach += step;
            // Half way the item's mass joins the root: 0.02 m ahead with no pull.
            if (i == n / 2)
            {
                rig.Reach += new Vector3(0f, 0f, 0.02f);
                rig.Jump = new Vector3(0f, 0f, 0.02f);
            }
            rig.Run(Dt, _ => { });
            Assert.InRange(rig.ArmsGap, 0f, step.Length() + 1e-4f);
        }
        Assert.InRange(rig.ArmsGap, 0f, 0.004f);
        Assert.InRange(rig.Gap, 0f, 0.004f);
        Assert.InRange(rig.Debt, 0f, 0.004f);
    }

    [Fact]
    public void APausedWorld_MovesNoView()
    {
        var arms = new ArmsShift();
        arms.Step(Vector2.Zero, 0f);
        var off = arms.Step(new Vector2(0f, 0.07f), 0f, null, Dt);
        for (int i = 0; i < 300; i++)
            Assert.Equal(off, arms.Step(new Vector2(0f, 0.07f), 0f, null, 0f));
    }

    [Fact]
    public void AnItemHeldForMinutes_AndAWalkAfter_OweNothing()
    {
        // The hold glides the view back onto the body over 120 s and lets go in a walk.
        var rig = Standing();
        rig.Reach = new Vector3(0f, 0f, 0.13f);
        rig.Run(120f, _ => { });
        Assert.InRange(rig.Debt, 0f, 1e-3f);
        rig.Why = "moving";
        rig.Run(1f, k => rig.Trunk = new Vector3(0.8f * k, 0f, 0f));
        Assert.InRange(rig.Debt, 0f, 1e-3f);
        Assert.InRange(rig.Gap, 0f, 1e-3f);
    }

    [Fact]
    // The slip itself is 0.002 m.
    public void ABodySlippingToAndFro_OwesNothingForTheArms()
    {
        var rig = Standing();
        Arms(rig, Behind);
        rig.Why = ViewHoldGate.LeanReason;
        rig.Own = true;
        rig.Run(3f, k => rig.Trunk = new Vector3(0f, 0f, 0.002f * MathF.Sin(k * 60f * MathF.PI)));
        Assert.InRange(rig.Debt, 0f, 0.002f);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("moving", 1)]
    [InlineData(null, 60)]
    [InlineData("moving", 60)]
    public void ATurnWithAnItemInHand_MovesNoView_AndTheDebtIsTheEyesGap(string why, int frames)
    {
        // Recentered empty-handed, an item taken, then a snap or a smooth turn: the trunk swings round the whole mass
        // centre (0.11 m at 90 degrees, 0.08 m out), which the pivot walks back; the view must not swing with it.
        var rig = Standing();
        Arms(rig, new Vector3(0.03f, 0f, 0.13f));
        rig.Why = why;
        rig.Run(1f, _ => { });
        var view = rig.View;
        var centre = rig.Trunk + rig.Reach;
        var reach = rig.Reach;
        rig.Run(
            frames * Dt,
            k =>
            {
                rig.Heading = 90f * k;
                rig.Reach = RigMath.RotateYaw(rig.Heading, reach);
                rig.Trunk = centre - rig.Reach;
            }
        );
        Assert.InRange(Vector3.Distance(view, rig.View), 0f, 1e-3f);
        TestUtil.Near(rig.Gap, rig.Debt, 1e-3f);
    }

    [Fact]
    public void ABodyThatSteppedAway_IsStillOwed()
    {
        var rig = Standing();
        rig.Own = true;
        rig.Why = "moving";
        rig.Run(0.5f, k => rig.Trunk = new Vector3(0f, 0f, -0.1f * k));
        TestUtil.Near(0.1f, rig.Debt, 1e-3f);
    }

    [Fact]
    public void ArmsTurningWithTheBody_AreNoShift_AndADropStartsOver()
    {
        var arms = new ArmsShift();
        var reach = new Vector2(0.02f, 0.05f);
        arms.Step(YawMath.Rotate(reach, 30f), 30f);
        Assert.InRange(arms.Step(YawMath.Rotate(reach, 120f), 120f).Length(), 0f, 1e-5f);
        // Ahead of a body facing +X.
        var off = arms.Step(
            YawMath.Rotate(reach + new Vector2(0f, 0.04f), 90f),
            90f,
            new Vector2(0.04f, 0f)
        );
        TestUtil.Near(0.04f, off.X, 1e-5f);
        TestUtil.Near(0f, off.Y, 1e-5f);
        arms.Drop();
        Assert.Equal(Vector2.Zero, arms.Off);
        Assert.Equal(Vector2.Zero, arms.Step(Vector2.Zero, 0f));
    }

    [Theory]
    [InlineData(0f, 0.05f, 90f, 0f)]
    [InlineData(0.05f, 0f, 90f, 0f)]
    [InlineData(0.05f, -0.03f, 180f, 45f)]
    public void ABodyTurningUnderAStillHead_KeepsItsNeck(
        float side,
        float ahead,
        float turn,
        float rigTurn
    )
    {
        // The body turns rigidly about its whole mass centre, the arms and the item in it, and the neck stands off the
        // trunk's: a lever over the trunk alone swung it by the reach's chord (0.07 m at 90 degrees, 0.05 m out).
        const float neck = 0.2f;
        const float hips = 20f;
        var reach = new Vector2(side, ahead);
        var head = -reach + YawMath.Rotate(new Vector2(0f, neck), hips);
        // The rig turn alone, taken about the head: what it leaves is its own test's.
        var afterRig =
            BodyPivot.StepShift(
                rigTurn,
                hips,
                hips + rigTurn,
                Vector2.Zero,
                head,
                Vector2.Zero,
                0.15f,
                neck,
                YawMath.Rotate(reach, -hips)
            ) + Neck(hips + rigTurn, YawMath.Rotate(reach, rigTurn));
        var after =
            BodyPivot.StepShift(
                rigTurn,
                hips,
                hips + rigTurn + turn,
                Vector2.Zero,
                head,
                Vector2.Zero,
                0.15f,
                neck,
                YawMath.Rotate(reach, -hips)
            ) + Neck(hips + rigTurn + turn, YawMath.Rotate(reach, rigTurn + turn));
        Assert.InRange(Vector2.Distance(afterRig, after), 0f, 1e-4f);

        static Vector2 Neck(float heading, Vector2 reach) =>
            YawMath.Rotate(new Vector2(0f, neck), heading) - reach;
    }

    /// <summary>A long frame runs several physics steps on one frame's inputs (vr.45b: 10 steps, 0.012 m off).</summary>
    [Fact]
    public void ManyStepsOnOneFramesInputs_TurnTheBodyAsOneStepDoes()
    {
        var reach = new Vector2(0.03f, 0.05f);
        Vector2 Step(float from, float to) =>
            BodyPivot.StepShift(
                0f,
                from,
                to,
                Vector2.Zero,
                Vector2.Zero,
                Vector2.Zero,
                0.15f,
                0.2f,
                reach
            );
        var sum = Vector2.Zero;
        for (int i = 0; i < 10; i++)
            sum += Step(20f + 4f * i, 24f + 4f * i);
        Assert.InRange(Vector2.Distance(Step(20f, 60f), sum), 0f, 1e-4f);
    }
}
