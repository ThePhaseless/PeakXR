namespace PeakXR.Core.Tests;

/// <summary>The arms move the mass centre the view rides, not the body: neither the view nor the stance may follow them
/// (#318, #368). Mirrors RigDriver's chain: the root less <see cref="ArmsShift"/>, the view hold, the absorb, and the debt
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

        /// <summary>What an item taken this frame moves the root by.</summary>
        public Vector3 Welded;

        readonly ViewHold _hold = new();
        readonly ArmsShift _arms = new();
        Vector3 _goal;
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
            var off = _arms.Step(
                new Vector2(Reach.X, Reach.Z),
                Heading,
                Why is null or ViewHoldGate.LeanReason,
                Dt,
                new Vector2(Welded.X, Welded.Z)
            );
            Welded = Vector3.Zero;
            // RigDriver.RigidShift.
            var shift = new Vector3(-_arms.Rigid.X, 0f, -_arms.Rigid.Y);
            _anchor += shift;
            _room -= shift;
            _hold.Shift(shift);
            _goal = Trunk + Reach - new Vector3(off.X, 0f, off.Y);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWalkEndingWithTheArmsElsewhere_MovesNoView_AndOwesTheGapWithinSeconds(bool own)
    {
        var rig = Standing();
        rig.Why = "moving";
        rig.Own = own;
        // The arms go back, the trunk forward, round a mass centre on its course.
        var centre = rig.Trunk + rig.Reach;
        rig.Run(
            0.5f,
            k =>
            {
                rig.Reach = Vector3.Lerp(Ahead, Behind, k);
                rig.Trunk = centre - rig.Reach;
            }
        );
        rig.Run(1f, _ => { });
        var view = rig.View;
        rig.Why = null;
        rig.Own = false;
        float before = rig.Debt;
        for (int i = 0; i < 360; i++)
        {
            rig.Run(Dt, _ => { });
            // Up to 0.08 m comes back, never faster than its glide.
            Assert.InRange(MathF.Abs(rig.Debt - before), 0f, 0.0015f);
            before = rig.Debt;
        }
        Assert.InRange(Vector3.Distance(view, rig.View), 0f, 1e-3f);
        TestUtil.Near(rig.Gap, rig.Debt, 1e-3f);
    }

    [Fact]
    public void ArmsRaisedStandingAndLoweredWalking_AddUpToNothing()
    {
        // The trunk stays under a standing reach and swings back under a walking one, so the two do not cancel: with the
        // reach only kept, each round left the view another 0.036 m off the eyes. A 5 s walk leaves 0.002 m of it.
        var rig = Standing();
        for (int round = 0; round < 8; round++)
        {
            rig.Why = null;
            Arms(rig, Ahead + new Vector3(0f, 0f, 0.036f));
            rig.Run(1f, _ => { });
            rig.Why = "body";
            var start = rig.Trunk + rig.Reach;
            rig.Run(
                5f,
                k =>
                {
                    rig.Reach = Vector3.Lerp(
                        Ahead + new Vector3(0f, 0f, 0.036f),
                        Ahead,
                        MathF.Min(10f * k, 1f)
                    );
                    rig.Trunk = start + new Vector3(10f * k, 0f, 0f) - rig.Reach;
                }
            );
            rig.Why = null;
            rig.Run(3f, _ => { });
            // Under the lean's dead band.
            Assert.InRange(rig.Gap, 0f, BodyLean.WantDeadband);
            TestUtil.Near(rig.Gap, rig.Debt, 2e-3f);
        }
    }

    [Fact]
    public void AReachTakenForAWalksSwing_IsPutRightOnceTheBodyStands()
    {
        // The gate closes on a standing body for a moment while the arms go back over a still trunk.
        var rig = Standing();
        rig.Own = true;
        rig.Why = "body";
        Arms(rig, Behind);
        Assert.True(rig.Debt > 0.04f, $"{rig.Debt}");
        rig.Why = null;
        rig.Own = false;
        rig.Run(5f, _ => { });
        Assert.InRange(rig.Debt, 0f, 1e-3f);
    }

    [Fact]
    public void AnItemTakenInAWalk_JoltsNoView()
    {
        var rig = Standing();
        rig.Why = "moving";
        rig.Welded = new Vector3(0f, 0f, 0.08f);
        rig.Reach += rig.Welded;
        var view = rig.View;
        rig.Run(1f, _ => { });
        Assert.InRange(Vector3.Distance(view, rig.View), 0f, 1e-3f);
        Assert.InRange(rig.Debt, 0f, 1e-3f);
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
        var off = arms.Step(YawMath.Rotate(reach + new Vector2(0f, 0.04f), 90f), 90f);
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
                reach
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
                reach
            ) + Neck(hips + rigTurn + turn, YawMath.Rotate(reach, rigTurn + turn));
        Assert.InRange(Vector2.Distance(afterRig, after), 0f, 1e-4f);

        static Vector2 Neck(float heading, Vector2 reach) =>
            YawMath.Rotate(new Vector2(0f, neck), heading) - reach;
    }
}
