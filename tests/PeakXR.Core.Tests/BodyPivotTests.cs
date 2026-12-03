namespace PeakXR.Core.Tests;

public class BodyPivotTests
{
    const float Step = 1f / 50f;
    const float Start = 0.15f;

    // Default neck: 0.09 m back from the eyes (BodySlotLayout.NeckFromHead), level part only.
    const float NeckBack = 0.09f;

    static Vector2 Forward(float yawDeg) => YawMath.Rotate(new Vector2(0f, 1f), yawDeg);

    /// <summary>The model D0 reads: N = the level neck under a level head turned to
    /// <paramref name="headYaw"/>, S = the root plus the eye term along the heading, less what the pivot owes.</summary>
    static Vector2 Debt(
        Vector2 head,
        float headYaw,
        Vector2 root,
        float heading,
        float eyeLessNeck,
        Vector2 owed
    )
    {
        var neck = head - NeckBack * Forward(headYaw);
        var bodyNeck = root + eyeLessNeck * Forward(heading);
        return neck - bodyNeck - owed;
    }

    /// <summary>A head placed so the debt is <paramref name="debt"/> for that root, heading and head yaw.</summary>
    static Vector2 HeadFor(
        Vector2 debt,
        float headYaw,
        Vector2 root,
        float heading,
        float eyeLessNeck
    ) => root + eyeLessNeck * Forward(heading) + debt + NeckBack * Forward(headYaw);

    static void Near(Vector2 expected, Vector2 actual, float tol, string what = "")
    {
        Assert.True(
            Vector2.Distance(expected, actual) <= tol,
            $"{what} expected {expected}, got {actual} ({Vector2.Distance(expected, actual)} off)"
        );
    }

    [Theory]
    [InlineData(15f)]
    [InlineData(30f)]
    [InlineData(45f)]
    [InlineData(90f)]
    [InlineData(-90f)]
    [InlineData(135f)]
    [InlineData(180f)]
    public void ARigTurn_CarriesTheEyeTermAndTheDebtUpToStart(float snap)
    {
        const float eye = 0.2f;
        var root = new Vector2(3.1f, -7.4f);
        const float heading = 25f;
        var dir = Vector2.Normalize(new Vector2(0.6f, 0.8f));
        foreach (float glance in new[] { 0f, 40f })
        {
            foreach (float size in new[] { 0f, 0.1f, 0.35f, 1f })
            {
                var debt = dir * size;
                var head = HeadFor(debt, heading + glance, root, heading, eye);
                Near(debt, Debt(head, heading + glance, root, heading, eye, Vector2.Zero), 1e-5f);

                var shift = BodyPivot.RigShift(snap, root, head, debt, Start);

                // The rig turns about the head: the head stays, its yaw and the heading turn by the snap.
                var after = Debt(
                    head,
                    heading + glance + snap,
                    root + shift,
                    heading + snap,
                    eye,
                    Vector2.Zero
                );
                var kept = size > Start ? dir * Start : debt;
                Near(
                    YawMath.Rotate(kept, snap) + (debt - kept),
                    after,
                    1e-4f,
                    $"glance {glance} debt {size}"
                );

                float bound =
                    2f
                    * MathF.Abs(MathF.Sin(snap * UnityQuat.Deg2Rad / 2f))
                    * (eye + NeckBack + Start);
                Assert.True(
                    shift.Length() <= bound + 1e-5f,
                    $"travel {shift.Length()} past {bound}"
                );
            }
        }
    }

    [Theory]
    [InlineData(30f, 25)]
    [InlineData(30f, 72)]
    [InlineData(30f, 90)]
    [InlineData(30f, 144)]
    [InlineData(90f, 25)]
    [InlineData(90f, 72)]
    [InlineData(90f, 90)]
    [InlineData(90f, 144)]
    public void ASnapBeforeTheStep_KeepsTheDebtContinuous(float snap, int hz)
    {
        const float eye = 0.2f;
        var root = new Vector2(-1.3f, 4.2f);
        const float heading = -40f;
        var debt = new Vector2(0.06f, -0.08f); // inside Start: the whole debt turns with the room
        var head = HeadFor(debt, heading, root, heading, eye);
        var queue = new PivotQueue();

        // The snap lands in Update; BodyFacing's heading already carries it, the rig yaw counted does not.
        float headYaw = heading + snap;
        float bodyHeading = heading + snap;
        var turned = YawMath.Rotate(debt, snap);
        var provisional = Vector2.Zero;
        int frames = Math.Max(1, hz / 50);
        for (int f = 0; f < frames; f++)
        {
            provisional = BodyPivot.RigShift(snap, root, head, debt, Start);
            var d0 = Debt(head, headYaw, root, bodyHeading, eye, queue.Pending + provisional);
            Near(turned, d0, 1e-4f, $"frame {f}");
        }

        // The step counts the turn from the same root, head and debt.
        float time = 1f;
        Assert.True(
            queue.Step(
                time,
                BodyPivot.RigShift(snap, root, head, debt, Start),
                true,
                false,
                out var piece
            )
        );
        Near(provisional, queue.Pending + piece, 1e-6f, "queued shift");
        root += piece;
        for (int s = 0; s < 10; s++)
        {
            Near(
                turned,
                Debt(head, headYaw, root, bodyHeading, eye, queue.Pending),
                1e-4f,
                $"step {s}"
            );
            time += Step;
            queue.Step(time, Vector2.Zero, true, false, out piece);
            root += piece;
        }
        Assert.Equal(Vector2.Zero, queue.Pending);
    }

    [Theory]
    [InlineData(5f)]
    [InlineData(30f)]
    [InlineData(90f)]
    [InlineData(180f)]
    [InlineData(-90f)]
    public void ABodyTurn_UnderAStillHead_KeepsTheDebt(float turn)
    {
        foreach (float eyeX in new[] { 0.12f, 0.29f })
        {
            float eye = eyeX - NeckBack;
            var root = new Vector2(2f, 2f);
            const float heading = 70f;
            var debt = new Vector2(0.04f, 0.02f);
            var head = HeadFor(debt, heading, root, heading, eye);
            var queue = new PivotQueue();
            var shift = BodyPivot.BodyShift(turn, heading, eye);
            Near(
                debt,
                Debt(head, heading, root, heading + turn, eye, shift),
                1e-4f,
                $"eye {eyeX} provisional"
            );

            float time = 0f;
            queue.Step(time, shift, true, false, out var piece);
            root += piece;
            for (int s = 0; s < 20; s++)
            {
                Near(
                    debt,
                    Debt(head, heading, root, heading + turn, eye, queue.Pending),
                    1e-4f,
                    $"eye {eyeX} step {s}"
                );
                time += Step;
                queue.Step(time, Vector2.Zero, true, false, out piece);
                root += piece;
            }
        }
    }

    [Fact]
    public void AFullCircle_SumsToZero()
    {
        const float eye = 0.2f;
        var root = new Vector2(5f, -1f);
        var start = root;
        float heading = 10f;
        var debt = new Vector2(0.07f, 0.05f);
        var head = HeadFor(debt, heading, root, heading, eye);
        for (int i = 0; i < 12; i++)
        {
            root += BodyPivot.RigShift(30f, root, head, debt, Start);
            heading += 30f;
            debt = Debt(head, heading, root, heading, eye, Vector2.Zero);
        }
        Near(start, root, 1e-4f, "rig turns");

        var sum = Vector2.Zero;
        for (int i = 0; i < 4; i++)
        {
            sum += BodyPivot.BodyShift(90f, heading, eye);
            heading += 90f;
        }
        Near(Vector2.Zero, sum, 1e-5f, "body turns");
    }

    [Fact]
    public void IsCappedPerStep_AndThePiecesAddUpToTheWhole()
    {
        var queue = new PivotQueue();
        var shift = new Vector2(0.138f, -0.184f); // 0.23 m
        var sum = Vector2.Zero;
        int steps = 0;
        float time = 0f;
        queue.Step(time, shift, true, false, out var piece);
        while (piece != Vector2.Zero)
        {
            Assert.True(piece.Length() <= BodyPivot.MaxPiece + 1e-6f, $"piece {piece.Length()}");
            sum += piece;
            steps++;
            time += Step;
            queue.Step(time, Vector2.Zero, true, false, out piece);
        }
        Assert.Equal(5, steps);
        Near(shift, sum, 1e-6f);
        Near(shift, queue.Applied, 1e-6f);
        Assert.True(queue.Pending.Length() < 1e-6f);
        Assert.Equal(Vector2.Zero, queue.Refused);
    }

    [Theory]
    [InlineData(150f, 0.822f)]
    [InlineData(60f, 0.329f)]
    public void RigSpeed_IsTheRootsArmFromTheHeadTimesTheRate(float degPerSecond, float expected)
    {
        // vr.300's level stand: the root 0.314 m behind the head, no debt (#205).
        var head = new Vector2(1f, 2f);
        var root = head - new Vector2(0f, 0.314f);
        Assert.Equal(
            expected,
            BodyPivot.RigSpeed(degPerSecond, root, head, Vector2.Zero, Start),
            3
        );
        Assert.Equal(
            expected,
            BodyPivot.RigSpeed(-degPerSecond, root, head, Vector2.Zero, Start),
            3
        );
    }

    [Fact]
    public void RigSpeed_MatchesRigShiftPerSecond_WithADebtPastTheBand()
    {
        var head = new Vector2(1f, 2f);
        var root = new Vector2(0.8f, 1.7f);
        var debt = new Vector2(0.3f, 0.1f);
        float perStep = BodyPivot.RigShift(90f * 0.001f, root, head, debt, Start).Length() / 0.001f;
        Assert.Equal(perStep, BodyPivot.RigSpeed(90f, root, head, debt, Start), 3);
    }

    [Fact]
    public void TheCapKeepsUp_At150DegPerSecondAnd720DegPerSecondCatchUps()
    {
        // A 150 deg/s smooth rig turn on the 0.45 m bound (eye term, neck and Start).
        var queue = new PivotQueue();
        var root = new Vector2(0f, 0f);
        var head = root + new Vector2(0.45f, 0f);
        float time = 0f;
        for (int s = 0; s < 50; s++)
        {
            var shift = BodyPivot.RigShift(150f * Step, root, head, Vector2.Zero, Start);
            queue.Step(time, shift, true, false, out var piece);
            Assert.True(
                queue.Pending.Length() < 1e-6f,
                $"rig turn backlog {queue.Pending.Length()} at step {s}"
            );
            root += piece; // the head stays: the rig turns about it
            time += Step;
        }

        // A 720 deg/s catch-up about the neck point with the widest eye model (0.29 m less the neck). Its 14.4 degree
        // step queues 2·sin(7.2°)·0.2 = 0.0501 m, a hair over the cap: the backlog stays under 5 mm through a whole
        // circle and lands in the next step.
        queue = new PivotQueue();
        float heading = 0f;
        for (int s = 0; s < 25; s++)
        {
            var shift = BodyPivot.BodyShift(720f * Step, heading, 0.29f - NeckBack);
            queue.Step(time, shift, true, false, out _);
            Assert.True(
                queue.Pending.Length() < 0.005f,
                $"catch-up backlog {queue.Pending.Length()} at step {s}"
            );
            heading += 720f * Step;
            time += Step;
        }
        queue.Step(time, Vector2.Zero, true, false, out _);
        Assert.True(queue.Pending.Length() < 1e-6f, $"catch-up left {queue.Pending.Length()}");
    }

    [Theory]
    [InlineData(90f, 20f)]
    [InlineData(30f, -45f)]
    [InlineData(-180f, 60f)]
    public void ARigAndABodyTurnInOneStep_Compose(float rigTurn, float bodyTurn)
    {
        const float eye = 0.15f;
        var root = new Vector2(1f, 1f);
        const float heading = 15f;
        var debt = new Vector2(-0.2f, 0.1f); // past Start: only Dk turns
        var head = HeadFor(debt, heading, root, heading, eye);
        var shift =
            BodyPivot.RigShift(rigTurn, root, head, debt, Start)
            + BodyPivot.BodyShift(bodyTurn, heading + rigTurn, eye);
        var after = Debt(
            head,
            heading + rigTurn,
            root + shift,
            heading + rigTurn + bodyTurn,
            eye,
            Vector2.Zero
        );
        var kept = Vector2.Normalize(debt) * Start;
        Near(YawMath.Rotate(kept, rigTurn) + (debt - kept), after, 1e-4f);
    }

    /// <summary>The stance's D0 as RigDriver measures it: the drawn neck at the chest's heading, less the held twist.</summary>
    static Vector2 StanceDebt(
        Vector2 head,
        float headYaw,
        Vector2 root,
        float hips,
        float torso,
        float eyeLessNeck,
        Vector2 owed
    ) =>
        Debt(head, headYaw, root, torso, eyeLessNeck, owed)
        - BodyPivot.HeldTwist(hips, torso, eyeLessNeck);

    [Theory]
    [InlineData(25f)]
    [InlineData(-40f)]
    [InlineData(90f)]
    public void AChestOnlyTurn_QueuesNothing_AndKeepsTheDebt(float twist)
    {
        const float eye = 0.155f;
        var root = new Vector2(0.4f, -2f);
        const float hips = 30f;
        var debt = new Vector2(0.03f, -0.05f);
        var head = HeadFor(debt, hips, root, hips, eye);
        Near(debt, StanceDebt(head, hips, root, hips, hips, eye, Vector2.Zero), 1e-5f, "untwisted");
        for (int s = 1; s <= 10; s++)
        {
            float torso = hips + twist * s / 10f;
            Assert.Equal(
                Vector2.Zero,
                BodyPivot.StepShift(0f, hips, hips, root, head, debt, Start, eye)
            );
            Near(
                debt,
                StanceDebt(head, hips, root, hips, torso, eye, Vector2.Zero),
                1e-5f,
                $"step {s}"
            );
        }
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(-40f)]
    [InlineData(90f)]
    public void TheHipsSteppingOntoTheChest_QueueWhatTheOldChestTurnDid(float twist)
    {
        const float eye = 0.155f;
        var root = new Vector2(-3f, 1.5f);
        const float t0 = -20f;
        float torso = t0 + twist;
        var debt = new Vector2(-0.04f, 0.02f);
        // The chest turned first under a still head and queued nothing: the drawn neck sits off by the held twist.
        var head = HeadFor(debt, t0, root, t0, eye);
        Near(debt, StanceDebt(head, t0, root, t0, torso, eye, Vector2.Zero), 1e-5f, "held");

        var queue = new PivotQueue();
        var total = Vector2.Zero;
        float hips = t0;
        float time = 0f;
        while (MathF.Abs(BodySlotLayout.DeltaAngle(hips, torso)) > 1e-4f)
        {
            float step = Math.Clamp(BodySlotLayout.DeltaAngle(hips, torso), -2.4f, 2.4f);
            var shift = BodyPivot.StepShift(0f, hips, hips + step, root, head, debt, Start, eye);
            total += shift;
            hips += step;
            queue.Step(time, shift, true, false, out var piece);
            root += piece;
            time += Step;
            Near(
                debt,
                StanceDebt(head, t0, root, hips, torso, eye, queue.Pending),
                1e-4f,
                $"hips {hips}"
            );
        }
        Near(BodyPivot.BodyShift(twist, t0, eye), total, 1e-4f, "total");
        Near(Vector2.Zero, BodyPivot.HeldTwist(hips, torso, eye), 1e-4f, "twist left");
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(25f)]
    [InlineData(-40f)]
    [InlineData(90f)]
    [InlineData(180f)]
    public void TheHeldTwist_IsTheChordOfTheNeckRound(float twist)
    {
        const float eye = 0.155f;
        float size = BodyPivot.HeldTwist(70f, 70f + twist, eye).Length();
        Assert.Equal(2f * eye * MathF.Abs(MathF.Sin(twist * UnityQuat.Deg2Rad / 2f)), size, 1e-5f);
    }

    [Theory]
    [InlineData(float.NaN, 10f)]
    [InlineData(10f, float.NaN)]
    [InlineData(float.PositiveInfinity, 10f)]
    public void TheHeldTwist_OfNoHeading_IsZero(float hips, float torso) =>
        Assert.Equal(Vector2.Zero, BodyPivot.HeldTwist(hips, torso, 0.155f));

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void ARigShift_OfNoAngle_IsZero(float turn) =>
        Assert.Equal(
            Vector2.Zero,
            BodyPivot.RigShift(turn, new Vector2(0.3f, 0.1f), Vector2.Zero, Vector2.Zero, Start)
        );

    [Theory]
    [InlineData(float.NaN, 10f)]
    [InlineData(float.PositiveInfinity, 10f)]
    [InlineData(float.NegativeInfinity, 10f)]
    [InlineData(10f, float.NaN)]
    [InlineData(10f, float.PositiveInfinity)]
    [InlineData(10f, float.NegativeInfinity)]
    public void ABodyShift_OfNoAngle_IsZero(float delta, float after) =>
        Assert.Equal(Vector2.Zero, BodyPivot.BodyShift(delta, after, 0.155f));

    [Fact]
    public void AStepShift_FromNoHips_IsZero() =>
        Assert.Equal(
            Vector2.Zero,
            BodyPivot.StepShift(
                45f,
                float.NaN,
                10f,
                Vector2.One,
                Vector2.Zero,
                Vector2.Zero,
                Start,
                0.155f
            )
        );

    [Theory]
    [InlineData(45f)]
    [InlineData(-90f)]
    [InlineData(180f)]
    public void ARigTurnWhileTwisted_CountsTheTwistOnce(float snap)
    {
        const float eye = 0.2f;
        var root = new Vector2(2f, -1f);
        const float hips = 10f;
        const float torso = 50f;
        // Inside the band, but past it with the 0.137 m held twist added: counted twice, part of it would stay behind.
        var held = BodyPivot.HeldTwist(hips, torso, eye);
        var debt = Vector2.Normalize(held) * 0.1f;
        Assert.True((debt + held).Length() > Start);
        var head = HeadFor(debt, hips, root, hips, eye);
        Near(debt, StanceDebt(head, hips, root, hips, torso, eye, Vector2.Zero), 1e-5f, "before");

        var shift = BodyPivot.StepShift(snap, hips, hips + snap, root, head, debt, Start, eye);
        Near(BodyPivot.RigShift(snap, root, head, debt, Start), shift, 1e-6f, "queued");
        var after = StanceDebt(
            head,
            hips + snap,
            root + shift,
            hips + snap,
            torso + snap,
            eye,
            Vector2.Zero
        );
        Near(YawMath.Rotate(debt, snap), after, 1e-4f, "after");

        var twice = BodyPivot.RigShift(snap, root, head, debt + held, Start);
        Assert.True(Vector2.Distance(shift, twice) > 0.005f, "the drawn debt would count it twice");
    }

    [Theory]
    [InlineData(30f)]
    [InlineData(45f)]
    public void APieceOnASlope_FollowsTheGroundNormal(float slopeDeg)
    {
        foreach (float uphill in new[] { 0f, 60f, -135f })
        {
            // A plane rising toward `uphill` at `slopeDeg`; its normal leans the other way.
            float r = slopeDeg * UnityQuat.Deg2Rad;
            var up = Forward(uphill);
            var normal = new Vector3(-up.X * MathF.Sin(r), MathF.Cos(r), -up.Y * MathF.Sin(r));
            var origin = new Vector3(2f, 10f, -3f);
            float OnPlane(Vector3 p) => Vector3.Dot(normal, p - origin);

            var left = PlanePoint(origin, normal, new Vector2(-0.12f, 0.02f));
            var right = PlanePoint(origin, normal, new Vector2(0.12f, -0.02f));
            foreach (
                var piece in new[]
                {
                    new Vector2(0.05f, 0f),
                    new Vector2(0f, -0.05f),
                    new Vector2(0.03f, 0.04f),
                }
            )
            {
                float y = BodyPivot.SlopeY(piece, normal);
                var move = new Vector3(piece.X, y, piece.Y);
                Assert.True(
                    MathF.Abs(OnPlane(left + move)) < 1e-3f,
                    $"left foot off the plane by {OnPlane(left + move)}"
                );
                Assert.True(
                    MathF.Abs(OnPlane(right + move)) < 1e-3f,
                    $"right foot off the plane by {OnPlane(right + move)}"
                );
            }
        }
    }

    static Vector3 PlanePoint(Vector3 origin, Vector3 normal, Vector2 level) =>
        new(
            origin.X + level.X,
            origin.Y - (normal.X * level.X + normal.Z * level.Y) / normal.Y,
            origin.Z + level.Y
        );

    [Fact]
    public void SlopeY_IsZeroOnLevelGroundAndForANormalWithNoUpPart()
    {
        Assert.Equal(0f, BodyPivot.SlopeY(new Vector2(0.05f, 0.02f), Vector3.UnitY));
        Assert.Equal(0f, BodyPivot.SlopeY(new Vector2(0.05f, 0.02f), Vector3.UnitX));
    }

    [Fact]
    public void ASweptHit_RefusesThePieceAndTheQueue_IntoRest()
    {
        var queue = new PivotQueue();
        var shift = new Vector2(0.12f, 0f);
        queue.Step(0f, shift, true, false, out var piece);
        Near(new Vector2(0.05f, 0f), piece, 1e-6f);
        queue.Refuse();
        Near(shift, queue.Refused, 1e-6f);
        Assert.Equal(Vector2.Zero, queue.Pending);
        Assert.Equal(Vector2.Zero, queue.Applied);
    }

    [Fact]
    public void TheItemTakesTheRigTurnsShare_AllOfItForARigTurnAlone()
    {
        // A snap's chord past MaxPiece lands over three steps; the controllers turned with the rig at once, so the
        // item takes every piece the body does.
        var queue = new PivotQueue();
        var rig = new Vector2(0.09f, -0.04f);
        float time = 0f;
        var landed = Vector2.Zero;
        for (int s = 0; s < 3; s++, time += Step)
        {
            queue.Step(
                time,
                s == 0 ? rig : Vector2.Zero,
                s == 0 ? rig : Vector2.Zero,
                true,
                false,
                out var piece,
                out var item
            );
            Assert.Equal(piece, item);
            landed += item;
        }
        Near(rig, landed, 1e-6f);
    }

    [Fact]
    public void TheItemTakesTheRigTurnsShare_NoneOfTheHipsOwnChange()
    {
        // The hips' own change moves the body under a still view: the controllers stay, so the item does too, also
        // where its piece lands with no turn on a later step.
        var queue = new PivotQueue();
        var hips = new Vector2(0.03f, 0.04f);
        float time = 0f;
        var body = Vector2.Zero;
        for (int s = 0; s < 3; s++, time += Step)
        {
            queue.Step(
                time,
                s == 0 ? hips * 2f : Vector2.Zero,
                Vector2.Zero,
                true,
                false,
                out var piece,
                out var item
            );
            Assert.Equal(Vector2.Zero, item);
            body += piece;
        }
        Near(hips * 2f, body, 1e-6f);
    }

    [Fact]
    public void TheItemTakesTheRigTurnsShare_OfAMixedStep()
    {
        var queue = new PivotQueue();
        var rig = new Vector2(0.08f, 0f);
        var hips = new Vector2(0f, 0.03f);
        float time = 0f;
        var body = Vector2.Zero;
        var items = Vector2.Zero;
        for (int s = 0; s < 4; s++, time += Step)
        {
            queue.Step(
                time,
                s == 0 ? rig + hips : Vector2.Zero,
                s == 0 ? rig : Vector2.Zero,
                true,
                false,
                out var piece,
                out var item
            );
            Assert.True(item.Length() <= BodyPivot.MaxPiece + 1e-6f);
            body += piece;
            items += item;
        }
        Near(rig + hips, body, 1e-6f);
        Near(rig, items, 1e-6f);
    }

    [Fact]
    public void TheItemTakesTheWholeRigShare_AfterTheBodysQueueRunsOut()
    {
        // A snap's chord with a same-step catch-up against it: the body owes 0.06 m, the item the rig's 0.12 m. The
        // body's queue runs dry on the second step, the item's lands its last 0.02 m on the third with no body piece,
        // so the caller moves the item on its own piece, not on the body's (#265).
        var queue = new PivotQueue();
        var rig = new Vector2(0.12f, 0f);
        var hips = new Vector2(-0.06f, 0f);
        float time = 0f;
        var body = Vector2.Zero;
        var items = Vector2.Zero;
        var last = Vector2.Zero;
        var lastItem = Vector2.Zero;
        for (int s = 0; s < 3; s++, time += Step)
        {
            queue.Step(
                time,
                s == 0 ? rig + hips : Vector2.Zero,
                s == 0 ? rig : Vector2.Zero,
                true,
                false,
                out last,
                out lastItem
            );
            body += last;
            items += lastItem;
        }
        Assert.Equal(Vector2.Zero, last);
        Near(new Vector2(0.02f, 0f), lastItem, 1e-6f);
        Near(rig + hips, body, 1e-6f);
        Near(rig, items, 1e-6f);
    }

    [Fact]
    public void AnItemStepShift_FromNoHips_IsZero_AsTheBodysIs()
    {
        // The first step has no hips: the body queues nothing, so the item may not take a share it never had.
        Assert.Equal(
            Vector2.Zero,
            BodyPivot.ItemStepShift(
                45f,
                float.NaN,
                10f,
                Vector2.One,
                Vector2.Zero,
                Vector2.Zero,
                Start
            )
        );
        Assert.Equal(
            Vector2.Zero,
            BodyPivot.ItemStepShift(
                45f,
                10f,
                float.NaN,
                Vector2.One,
                Vector2.Zero,
                Vector2.Zero,
                Start
            )
        );
        Assert.Equal(
            BodyPivot.RigShift(45f, Vector2.One, Vector2.Zero, Vector2.Zero, Start),
            BodyPivot.ItemStepShift(45f, 10f, 70f, Vector2.One, Vector2.Zero, Vector2.Zero, Start)
        );
    }

    [Fact]
    public void TheItemsShare_IsHeldInAPush_AndDroppedByARefusalOrAClear()
    {
        var queue = new PivotQueue();
        var rig = new Vector2(0.04f, 0f);
        queue.Step(0f, rig, rig, true, true, out _, out var held);
        Assert.Equal(Vector2.Zero, held);
        queue.Step(Step, Vector2.Zero, Vector2.Zero, true, false, out _, out var item);
        Near(rig, item, 1e-6f);

        queue.Step(2f * Step, rig * 3f, rig * 3f, true, false, out _, out _);
        queue.Refuse();
        queue.Step(3f * Step, Vector2.Zero, Vector2.Zero, true, false, out _, out item);
        Assert.Equal(Vector2.Zero, item);

        queue.Step(4f * Step, rig * 3f, rig * 3f, true, true, out _, out _);
        queue.Clear();
        queue.Step(5f * Step, Vector2.Zero, Vector2.Zero, true, false, out _, out item);
        Assert.Equal(Vector2.Zero, item);

        queue.Step(6f * Step, rig * 3f, rig * 3f, true, false, out _, out _);
        queue.Step(7f * Step, Vector2.Zero, Vector2.Zero, false, false, out _, out item);
        Assert.Equal(Vector2.Zero, item);
        queue.Step(8f * Step, Vector2.Zero, Vector2.Zero, true, false, out _, out item);
        Assert.Equal(Vector2.Zero, item);
    }

    [Fact]
    public void AClosedGate_RefusesTheShiftAndTheQueue()
    {
        var queue = new PivotQueue();
        queue.Step(0f, new Vector2(0.12f, 0f), true, false, out _);
        Assert.True(queue.Step(Step, new Vector2(0f, 0.03f), false, false, out var piece));
        Assert.Equal(Vector2.Zero, piece);
        Near(new Vector2(0.07f, 0.03f), queue.Refused, 1e-6f);
        Assert.Equal(Vector2.Zero, queue.Pending);
        Near(new Vector2(0.05f, 0f), queue.Applied, 1e-6f);
    }

    [Fact]
    public void DuringAPush_PIsHeld_AndLandsAfter()
    {
        // A snap during a stance push: the pivot queues its chord, neither applied nor refused, and lands it once the
        // push ends. D0 includes P meanwhile, so the walk closes the debt as if it had landed and the debt does not
        // move when it lands.
        const float eye = 0.2f;
        var root = new Vector2(0.5f, -2f);
        const float heading = 10f;
        var debt = new Vector2(0.03f, 0.05f);
        var head = HeadFor(debt, heading, root, heading, eye);
        var shift = BodyPivot.RigShift(45f, root, head, debt, Start);
        var turned = YawMath.Rotate(debt, 45f);
        var queue = new PivotQueue();
        float time = 0f;
        for (int s = 0; s < 10; s++, time += Step)
        {
            queue.Step(time, s == 0 ? shift : Vector2.Zero, true, true, out var piece);
            Assert.Equal(Vector2.Zero, piece);
            Near(shift, queue.Pending, 1e-6f, $"held step {s}");
            Near(turned, Debt(head, heading + 45f, root, heading + 45f, eye, queue.Pending), 1e-4f);
        }
        Assert.Equal(Vector2.Zero, queue.Refused);
        Assert.Equal(Vector2.Zero, queue.Applied);

        for (int s = 0; s < 10; s++, time += Step)
        {
            queue.Step(time, Vector2.Zero, true, false, out var piece);
            Assert.True(piece.Length() <= BodyPivot.MaxPiece + 1e-6f);
            root += piece;
            Near(
                turned,
                Debt(head, heading + 45f, root, heading + 45f, eye, queue.Pending),
                1e-4f,
                $"landing step {s}"
            );
        }
        Assert.Equal(Vector2.Zero, queue.Pending);
        Near(shift, queue.Applied, 1e-6f);
    }

    [Fact]
    public void Clear_DropsWhatIsQueued_AndRefusesNothing()
    {
        // A placement puts the view on the body where it stands.
        var queue = new PivotQueue();
        queue.Step(0f, new Vector2(0.12f, 0f), true, false, out _);
        queue.Clear();
        Assert.Equal(Vector2.Zero, queue.Pending);
        Assert.Equal(Vector2.Zero, queue.Refused);
        Near(new Vector2(0.05f, 0f), queue.Applied, 1e-6f);
        queue.Step(Step, Vector2.Zero, true, false, out var piece);
        Assert.Equal(Vector2.Zero, piece);
    }

    [Fact]
    public void TheSecondCallInOneFixedTime_DoesNothing()
    {
        var queue = new PivotQueue();
        Assert.True(queue.Step(3f, new Vector2(0.03f, 0f), true, false, out var piece));
        Near(new Vector2(0.03f, 0f), piece, 1e-6f);

        // CharacterItems.Equip runs the ragdoll's FixedUpdate by hand in the same tick.
        Assert.False(queue.Step(3f, new Vector2(0.04f, 0f), true, false, out piece));
        Assert.Equal(Vector2.Zero, piece);
        Assert.False(queue.Step(3f, new Vector2(0.04f, 0f), false, false, out _));
        Near(new Vector2(0.03f, 0f), queue.Applied, 1e-6f);
        Assert.Equal(Vector2.Zero, queue.Pending);
        Assert.Equal(Vector2.Zero, queue.Refused);

        Assert.True(queue.Step(3f + Step, Vector2.Zero, true, false, out _));
    }

    [Theory]
    [InlineData(30f)]
    [InlineData(-90f)]
    [InlineData(180f)]
    public void ARigidTurnAboutTheMassCentre_KeepsTheCentre(float degrees)
    {
        (Vector2 p, float m)[] points =
        [
            (new Vector2(1.2f, -0.4f), 8f),
            (new Vector2(0.9f, 0.3f), 3.5f),
            (new Vector2(1.6f, 0.1f), 1.2f),
            (new Vector2(1.1f, -0.9f), 0.6f),
        ];
        static Vector2 Centre((Vector2 p, float m)[] parts)
        {
            Vector2 sum = Vector2.Zero;
            float mass = 0f;
            foreach (var (p, m) in parts)
            {
                sum += p * m;
                mass += m;
            }
            return sum / mass;
        }

        var centre = Centre(points);
        var turned = Array.ConvertAll(
            points,
            part => (part.p + BodyPivot.TurnAbout(part.p, centre, degrees), part.m)
        );
        Near(centre, Centre(turned), 1e-5f, "mass centre");
    }

    [Fact]
    public void APointAtTheCentre_DoesNotMove() =>
        Assert.Equal(
            Vector2.Zero,
            BodyPivot.TurnAbout(new Vector2(2f, -3f), new Vector2(2f, -3f), 75f)
        );

    [Fact]
    public void AHalfTurn_MovesAPointByTwiceItsOffset()
    {
        var centre = new Vector2(2f, -3f);
        var offset = new Vector2(0.07f, -0.02f);
        Near(-2f * offset, BodyPivot.TurnAbout(centre + offset, centre, 180f), 1e-6f);
    }

    [Fact]
    public void ATurn_FollowsTheRigShiftSign()
    {
        // RigShift with no debt turns the root about the head; TurnAbout must agree.
        var root = new Vector2(3.1f, -7.4f);
        var head = new Vector2(3.3f, -7.1f);
        Near(
            BodyPivot.RigShift(40f, root, head, Vector2.Zero, Start),
            BodyPivot.TurnAbout(root, head, 40f),
            1e-6f
        );
    }

    [Fact]
    public void APartTurnOnASlope_KeepsThePartOnThePlane()
    {
        float r = 30f * UnityQuat.Deg2Rad;
        var up = Forward(60f);
        var normal = new Vector3(-up.X * MathF.Sin(r), MathF.Cos(r), -up.Y * MathF.Sin(r));
        var origin = new Vector3(2f, 10f, -3f);
        var part = PlanePoint(origin, normal, new Vector2(0.3f, -0.1f));
        var centre = new Vector2(origin.X, origin.Z);

        var d = BodyPivot.PartTurn(part, centre, 90f, normal, true);

        var level = BodyPivot.TurnAbout(new Vector2(part.X, part.Z), centre, 90f);
        Near(level, new Vector2(d.X, d.Z), 1e-6f, "level part");
        Assert.True(MathF.Abs(d.Y) > 1e-3f, "a slope turn should rise or fall");
        Assert.True(
            MathF.Abs(Vector3.Dot(normal, part + d - origin)) < 1e-4f,
            $"off the plane by {Vector3.Dot(normal, part + d - origin)}"
        );
    }

    [Fact]
    public void APartTurnNotGrounded_StaysLevel()
    {
        var normal = Vector3.Normalize(new Vector3(0.4f, 0.8f, -0.2f));
        var d = BodyPivot.PartTurn(
            new Vector3(1.3f, 4f, 0.2f),
            new Vector2(1f, 0f),
            90f,
            normal,
            false
        );
        Assert.Equal(0f, d.Y);
        Assert.True(new Vector2(d.X, d.Z).Length() > 0.1f);
    }

    [Fact]
    public void NaNDegrees_GiveNoTurn()
    {
        var point = new Vector2(1.3f, 0.2f);
        Assert.Equal(Vector2.Zero, BodyPivot.TurnAbout(point, Vector2.Zero, float.NaN));
        Assert.Equal(
            Vector3.Zero,
            BodyPivot.PartTurn(
                new Vector3(1.3f, 4f, 0.2f),
                Vector2.Zero,
                float.NaN,
                Vector3.UnitY,
                true
            )
        );
    }

    static readonly Vector3 Slab = new(0f, 0.866f, -0.5f);

    [Fact]
    public void TheLean_OnThe30DegreeSlab_IsHalfUphillAndFallsToTheRightAfterARightTurn()
    {
        Near(new Vector2(0f, 0.5f), BodyPivot.Lean(Slab, 0f), 1e-3f);
        Near(new Vector2(0f, -0.5f), BodyPivot.Lean(Slab, 180f), 1e-3f);
        Near(new Vector2(-0.5f, 0f), BodyPivot.Lean(Slab, 90f), 1e-3f);
        Assert.True(BodyPivot.Lean(Slab, 30f).X < -0.2f);
    }

    [Fact]
    public void TheLean_OnLevelGroundOrWithNoNormal_IsZero()
    {
        Assert.Equal(Vector2.Zero, BodyPivot.Lean(Vector3.UnitY, 40f));
        Assert.Equal(Vector2.Zero, BodyPivot.Lean(Vector3.Zero, 40f));
    }

    [Theory]
    [InlineData(0f, 0.866f, -0.5f)]
    [InlineData(0.2468f, 0.9694f, 0f)]
    [InlineData(-0.3f, 0.8f, 0.52f)]
    public void ALeanTurn_OfSettledValues_GivesTheTurnedHeadingsLean(float nx, float ny, float nz)
    {
        var normal = Vector3.Normalize(new Vector3(nx, ny, nz));
        foreach (float heading in new[] { 0f, 75f, -140f })
        foreach (float turn in new[] { 2.4f, 30f, -45f, 90f, 180f })
        {
            var turned = BodyPivot.LeanTurn(
                BodyPivot.Lean(normal, heading),
                normal,
                heading,
                heading + turn
            );
            Near(
                BodyPivot.Lean(normal, heading + turn),
                turned,
                1e-5f,
                $"heading {heading} turn {turn}"
            );
            Assert.InRange(turned.Length(), 0f, 1f);
        }
    }

    [Fact]
    public void ALeanTurn_KeepsTheWaterTermOnTheForwardValue()
    {
        // Just out of water the forward value still holds most of the game's -(1 - inWater), eased over 0.2 s.
        var water = new Vector2(0f, -0.7f);
        var turned = BodyPivot.LeanTurn(BodyPivot.Lean(Slab, 0f) + water, Slab, 0f, 90f);
        Near(BodyPivot.Lean(Slab, 90f) + water, turned, 1e-5f);
    }

    [Fact]
    public void ALeanTurn_KeepsAGapTheEasingHasNotClosed()
    {
        var gap = new Vector2(0.05f, -0.08f);
        var settled = BodyPivot.LeanTurn(BodyPivot.Lean(Slab, 20f), Slab, 20f, 50f);
        Near(
            settled + gap,
            BodyPivot.LeanTurn(BodyPivot.Lean(Slab, 20f) + gap, Slab, 20f, 50f),
            1e-5f
        );
    }

    [Fact]
    public void ALeanTurn_OnLevelGroundOrByNoFiniteHeading_ChangesNothing()
    {
        var lean = new Vector2(-0.2f, 0.4f);
        Assert.Equal(lean, BodyPivot.LeanTurn(lean, Vector3.UnitY, 10f, 100f));
        Assert.Equal(lean, BodyPivot.LeanTurn(lean, Slab, float.NaN, 30f));
        Assert.Equal(lean, BodyPivot.LeanTurn(lean, Slab, 0f, float.PositiveInfinity));
    }

    static Vector3 Turned(Vector3 v, float degrees)
    {
        var level = YawMath.Rotate(new Vector2(v.X, v.Z), degrees);
        return new Vector3(level.X, v.Y, level.Y);
    }

    static void Near(Vector3 expected, Vector3 actual, float tol) =>
        Assert.True((expected - actual).Length() <= tol, $"expected {expected}, got {actual}");

    [Fact]
    public void APoseChange_IsZeroForAPoseThatOnlyTurned()
    {
        var before = new Vector3(0.12f, -0.45f, 0.06f);
        Near(Vector3.Zero, BodyPivot.PoseChange(before, Turned(before, 30f), 30f), 1e-6f);
        Near(Vector3.Zero, BodyPivot.PoseChange(before, Turned(before, 180f), 180f), 1e-6f);
    }

    [Fact]
    public void APoseChange_IsWhatThePoseMovedThePartBesideTheTurn()
    {
        var before = new Vector3(0.12f, -0.45f, 0.06f);
        var moved = new Vector3(0.01f, -0.24f, 0.03f);
        Near(moved, BodyPivot.PoseChange(before, Turned(before, 180f) + moved, 180f), 1e-6f);
    }

    [Fact]
    public void APoseChange_ByNoFiniteAngle_IsZero() =>
        Assert.Equal(
            Vector3.Zero,
            BodyPivot.PoseChange(
                new Vector3(0.1f, -0.4f, 0f),
                new Vector3(0.3f, -0.2f, 0f),
                float.NaN
            )
        );

    [Fact]
    public void ALegJoint_AtTheFoot_LandsWhereTheTurnWroteTheFoot()
    {
        // The foot keeps its own height on the ground: 0.24 m under the hip's, where the pose has it 0.2 m under.
        var footPose = new Vector3(0.02f, -0.2f, -0.01f);
        var residual = BodyPivot.FootResidual(-0.26f, -0.02f, footPose);
        Near(new Vector3(0f, -0.24f, 0f), BodyPivot.LegJoint(footPose, residual, 1f), 1e-6f);
    }

    [Fact]
    public void ALegJoint_AtTheHip_MovesOnlyAsThePoseDoes()
    {
        var residual = BodyPivot.FootResidual(0.2f, 0f, new Vector3(0f, 0.1f, 0f));
        var thighPose = new Vector3(0.001f, 0.002f, 0f);
        Assert.Equal(thighPose, BodyPivot.LegJoint(thighPose, residual, 0f));
    }

    [Fact]
    public void ALegJoint_OnLevelGroundWithAnUnchangedPose_DoesNotMove()
    {
        var residual = BodyPivot.FootResidual(0f, 0f, Vector3.Zero);
        Assert.Equal(Vector3.Zero, BodyPivot.LegJoint(Vector3.Zero, residual, 0.5f));
    }

    [Fact]
    public void TheKneeShare_IsTheThighsPartOfTheLeg()
    {
        var hipJoint = new Vector3(0.1f, -0.05f, 0f);
        var knee = hipJoint + new Vector3(0f, -0.3f, 0.05f);
        var foot = knee + new Vector3(0f, -0.3f, -0.05f);
        Assert.Equal(0.5f, BodyPivot.KneeShare(hipJoint, knee, foot), 4);
        Assert.Equal(
            0.25f,
            BodyPivot.KneeShare(
                Vector3.Zero,
                new Vector3(0f, -0.1f, 0f),
                new Vector3(0f, -0.4f, 0f)
            ),
            4
        );
        Assert.Equal(0.5f, BodyPivot.KneeShare(hipJoint, hipJoint, hipJoint));
    }

    [Fact]
    public void ASmoothRigTurnsStep_PosesNoLegs()
    {
        // The fastest smooth turn setting (360 deg/s) on a 60 Hz physics step, and a whole 30 fps frame of it on one.
        Assert.False(BodyPivot.PosesLegs(360f / 60f));
        Assert.False(BodyPivot.PosesLegs(-360f / 30f));
        Assert.False(BodyPivot.PosesLegs(0f));
        Assert.False(BodyPivot.PosesLegs(float.NaN));
    }

    [Theory]
    [InlineData(15f)]
    // A 15 degree snap read back from the rig's rotation.
    [InlineData(14.9999f)]
    [InlineData(-20f)]
    [InlineData(30f)]
    [InlineData(-45f)]
    [InlineData(90f)]
    [InlineData(180f)]
    public void ASnapsStep_PosesTheLegs(float rigTurn) => Assert.True(BodyPivot.PosesLegs(rigTurn));

    [Fact]
    public void TheRecentre_TakesBackWhatTheLegsMoveTheMassCentre()
    {
        // Two knees of 4 kg in a 60 kg body, moved level by the pose.
        var moves = new[] { new Vector2(0.06f, -0.02f), new Vector2(0.05f, 0.03f) };
        const float KneeMass = 4f;
        const float BodyMass = 60f;
        var moment = (moves[0] + moves[1]) * KneeMass;
        var back = BodyPivot.Recentre(moment, BodyMass);
        // Every part takes the offset, so the centre moves by the knees' share plus the offset: nothing.
        Near(Vector2.Zero, moment / BodyMass + back, 1e-7f);
        Assert.True(back.Length() > 0.005f);
    }

    [Fact]
    public void TheRecentre_WithNoMass_IsZero() =>
        Assert.Equal(Vector2.Zero, BodyPivot.Recentre(new Vector2(0.1f, 0.2f), 0f));

    [Theory]
    [InlineData(40f, 0.166f)]
    [InlineData(-40f, 0.166f)]
    [InlineData(20f, 0.084f)]
    public void AChestTwist_SwingsTheNeckPointRoundTheSpine(float twist, float chord)
    {
        // The scout's neck point (its eyes less the neck offset) stands 0.243 m ahead of the spine joint (vr.303):
        // the lean takes this swing back out (AvatarPoseDriver.ApplyTorsoTwist), measured 0.166 m at 40 degrees.
        var spine = new Vector2(3f, -2f);
        var swing = BodyPivot.TurnAbout(spine + new Vector2(0f, 0.243f), spine, twist);
        Assert.Equal(chord, swing.Length(), 3);
        // Toward the side the chest turned to, and back.
        Assert.Equal(MathF.Sign(twist), MathF.Sign(swing.X));
        Assert.True(swing.Y < 0f);
    }
}
