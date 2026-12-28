namespace PeakXR.Core.Tests;

/// <summary>
/// The palm-out reach (#451). Poses are the right hand's in metres from a level eye at the origin, +Z ahead; every
/// row also runs mirrored for the left hand.
/// </summary>
public class PalmReachTests
{
    const float Hz = 90f;
    const int Friend = 1;

    static readonly bool[] Sides = { false, true };

    /// <summary>The estimated right shoulder of a level head.</summary>
    static readonly Vector3 S = new(0.18f, -0.25f, -0.09f);
    static readonly Vector3 HangHand = new(0.25f, -0.85f, 0f);
    static readonly Vector3 ToThigh = new(-1f, 0f, 0f);

    /// <summary>One hand fed at 90 Hz the way SocialHands feeds it, one friend offered.</summary>
    sealed class Sim
    {
        readonly bool left;
        readonly Vector3 shoulder;
        Vector3? last;
        int frame;

        public Sim(bool left)
        {
            this.left = left;
            shoulder = ReachOut.Shoulder(BodySlotLayout.NeckFromHead, 0f, left);
        }

        public PalmReach Reach { get; } = new();
        public float Now => frame / Hz;

        public void Frame(
            Vector3 hand,
            Vector3 palm,
            Vector3 friend,
            float grip = 0f,
            bool busy = false,
            bool helpable = true,
            bool catches = false,
            float? speed = null
        )
        {
            frame++;
            var h = Side(hand, left);
            float v = speed ?? (last is { } p ? Vector3.Distance(p, h) * Hz : 0f);
            last = h;
            if (catches && Reach.On)
                Reach.Catch(Now);
            var facing = Vector3.Transform(GripFrame.Palm(left), PalmTurn(left, Side(palm, left)));
            bool held = Reach.On && Reach.Holds(Now);
            float off = PalmReach.FacingDegrees(shoulder, h, facing, Side(friend, left), held);
            Reach.Begin();
            Reach.Offer(Friend, off, inRange: true, helpable, Now);
            Reach.Step(shoulder, h, facing, grip < ReachOut.OpenGrip, v, busy, Now);
        }

        /// <summary>Holds a good reach (arm out, palm on the friend) until it is on.</summary>
        public Sim Started(Vector3 friend, bool catches = false)
        {
            For(0.3f, () => Frame(ArmTo(friend), PalmOff(friend, 0f), friend, catches: catches));
            Assert.True(Reach.On);
            return this;
        }

        /// <summary>Steps for that long; true when the reach was on after every step.</summary>
        public bool For(float seconds, Action step)
        {
            bool always = true;
            for (int n = (int)MathF.Round(seconds * Hz); n > 0; n--)
            {
                step();
                always &= Reach.On;
            }
            return always;
        }
    }

    static Vector3 Side(Vector3 v, bool left) => left ? new Vector3(-v.X, v.Y, v.Z) : v;

    static Vector3 Dir(float yaw, float down)
    {
        float y = yaw * UnityQuat.Deg2Rad;
        float d = down * UnityQuat.Deg2Rad;
        return new(MathF.Sin(y) * MathF.Cos(d), -MathF.Sin(d), MathF.Cos(y) * MathF.Cos(d));
    }

    static Vector3 Turned(Vector3 v, Vector3 axis, float degrees) =>
        Vector3.Transform(
            v,
            Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), degrees * UnityQuat.Deg2Rad)
        );

    /// <summary>Shoulder to friend, pitched that many degrees down.</summary>
    static Vector3 PalmOff(Vector3 friend, float degrees)
    {
        var d = Vector3.Normalize(friend - S);
        return Turned(d, Vector3.Cross(Vector3.UnitY, d), degrees);
    }

    static Vector3 ArmTo(Vector3 friend, float stretch = 0.9f, float over = 0f) =>
        S + PalmOff(friend, -over) * (PalmReach.Arm * stretch);

    /// <summary>The grip rotation that faces the palm that way.</summary>
    static Quaternion PalmTurn(bool left, Vector3 palm)
    {
        var fingers = Vector3.Normalize(
            Vector3.Cross(palm, MathF.Abs(palm.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ)
        );
        var thumb = left ? Vector3.Cross(fingers, palm) : Vector3.Cross(palm, fingers);
        return UnityQuat.LookRotation(thumb, -fingers);
    }

    /// <summary>When the moving pose first turned the reach on, -1 never.</summary>
    static float StartsAt(
        bool left,
        Vector3 friend,
        Func<float, (Vector3 Hand, Vector3 Palm)> pose,
        float seconds = 0.5f,
        float grip = 0f,
        bool busy = false,
        bool helpable = true
    )
    {
        var sim = new Sim(left);
        for (int i = 0; i < seconds * Hz; i++)
        {
            var (hand, palm) = pose(i / Hz);
            sim.Frame(hand, palm, friend, grip, busy, helpable);
            if (sim.Reach.On)
                return i / Hz;
        }
        return -1f;
    }

    static void Starts(Vector3 friend, Vector3 hand, Vector3 palm)
    {
        foreach (bool left in Sides)
        {
            float at = StartsAt(left, friend, _ => (hand, palm));
            Assert.True(at is >= 0.149f and < 0.18f, $"left {left}: on at {at}");
        }
    }

    static void NeverStarts(
        Vector3 friend,
        Func<float, (Vector3 Hand, Vector3 Palm)> pose,
        float seconds = 0.5f,
        float grip = 0f,
        bool busy = false,
        bool helpable = true
    )
    {
        foreach (bool left in Sides)
        {
            float at = StartsAt(left, friend, pose, seconds, grip, busy, helpable);
            Assert.True(at < 0f, $"left {left}: on at {at}");
        }
    }

    [Fact]
    public void PalmTurn_FacesThePalmThere()
    {
        foreach (bool left in Sides)
        foreach (var palm in new[] { ToThigh, Dir(20f, 45f), Dir(0f, 90f), Dir(0f, 0f) })
            TestUtil.Near(
                palm,
                Vector3.Transform(GripFrame.Palm(left), PalmTurn(left, palm)),
                1e-3f
            );
    }

    // ---- starts ----

    [Theory]
    [InlineData(0f, 0f)] // standing, the friend level
    [InlineData(60f, 0f)] // over a ledge
    [InlineData(70f, 0f)]
    [InlineData(80f, 0f)]
    [InlineData(-45f, 0f)] // reaching up
    [InlineData(-45f, 30f)] // the arm above the line
    public void Starts_WithThePalmOnTheFriend(float down, float over)
    {
        var friend = Dir(0f, down) * 2.5f;
        Starts(friend, ArmTo(friend, over: over), PalmOff(friend, 45f));
    }

    [Theory]
    [InlineData(-30f)]
    [InlineData(30f)]
    public void Starts_WithTheArmBesideTheFriend(float beside)
    {
        var friend = Dir(0f, 0f) * 2.5f;
        var arm = Turned(ArmTo(friend) - S, Vector3.UnitY, beside);
        Starts(friend, S + arm, PalmOff(friend, 45f));
    }

    [Theory]
    [InlineData(-30f)]
    [InlineData(0f)]
    [InlineData(30f)]
    [InlineData(60f)]
    [InlineData(75f)]
    public void Starts_InTheGamesOwnReachPose(float lookDown)
    {
        var look = Dir(0f, lookDown);
        var palm = Turned(new Vector3(-0.47f, -0.81f, 0.34f), Vector3.UnitX, lookDown);
        Starts(S + look * 2.5f, S + look * 0.68f, Vector3.Normalize(palm));
    }

    // ---- never starts ----

    [Theory]
    [InlineData(0f)] // a handshake wrist, the fingers at the friend
    [InlineData(10f)]
    public void NeverStarts_WithAHandshakeWrist(float toedOut) =>
        NeverStarts(S + Vector3.UnitZ * 3f, _ => (S + Vector3.UnitZ * 0.68f, Inward(toedOut)));

    /// <summary>A thumb-up hand's palm: inward, turned ahead as the fingers toe out.</summary>
    static Vector3 Inward(float toedOut) => Turned(ToThigh, Vector3.UnitY, toedOut);

    [Theory]
    [InlineData(180f)] // turned away
    [InlineData(100f)] // down and past them
    public void NeverStarts_WithThePalmOffTheFriend(float off)
    {
        var friend = Dir(0f, 0f) * 3f;
        NeverStarts(friend, _ => (ArmTo(friend), PalmOff(friend, off)));
    }

    [Fact]
    public void NeverStarts_WithTheArmToTheSide()
    {
        var friend = S + Vector3.UnitZ * 3f;
        NeverStarts(friend, _ => (S + Vector3.UnitX * 0.68f, PalmOff(friend, 0f)));
    }

    [Theory]
    [InlineData(0.55f, 0f, false, true)] // half-bent arm
    [InlineData(0.9f, 0.4f, false, true)] // closing hand
    [InlineData(0.9f, 0f, true, true)] // something nearer at the hand
    [InlineData(0.9f, 0f, false, false)] // a friend who needs nothing
    public void NeverStarts_WithoutEachGate(float stretch, float grip, bool busy, bool helpable)
    {
        var friend = Dir(0f, 0f) * 3f;
        NeverStarts(
            friend,
            _ => (ArmTo(friend, stretch), PalmOff(friend, 0f)),
            grip: grip,
            busy: busy,
            helpable: helpable
        );
    }

    [Theory]
    [InlineData(0.2f, -0.45f, 0.25f)]
    [InlineData(0.05f, -0.45f, 0.25f)]
    [InlineData(0.1f, -0.55f, 0.2f)]
    [InlineData(0.1f, -0.35f, 0.2f)]
    [InlineData(0f, -0.043f, 0.256f)]
    public void NeverStarts_WithAHandOnTheBody(float x, float y, float z)
    {
        var hand = new Vector3(x, y, z);
        // The friend straight along the arm: only the arm's length keeps it out.
        var friend = S + Vector3.Normalize(hand - S) * 3f;
        NeverStarts(friend, _ => (hand, PalmOff(friend, 0f)));
    }

    /// <summary>Where the self-tests park an idle hand: it can neither start nor hold a reach.</summary>
    [Fact]
    public void TheParkingSpot_IsShortOfTheArmGate_HoweverTheHeadLooks()
    {
        foreach (bool left in Sides)
            for (float pitch = 0f; pitch <= 75f; pitch += 5f)
            for (float yaw = -30f; yaw <= 30f; yaw += 30f)
            {
                var neck = HeadNeck.Point(
                    Vector3.Zero,
                    UnityQuat.Euler(pitch, yaw, 0f),
                    BodySlotLayout.NeckFromHead,
                    1f
                );
                float stretch = ReachOut.Stretch(
                    ReachOut.Shoulder(neck, yaw, left),
                    Side(new Vector3(0.15f, -0.3f, 0.1f), left),
                    PalmReach.Arm
                );
                Assert.True(
                    stretch < PalmReach.MinStretch - ReachOut.StretchExit,
                    $"left {left}, pitch {pitch}, yaw {yaw}: {stretch}"
                );
            }
    }

    // ---- the hanging arm ----

    public static TheoryData<float, float> AroundAndBelow()
    {
        var rows = new TheoryData<float, float>
        {
            { 0f, 90f }, // straight below: #451 once armed here on purpose, reversed with the grip gone
            { 0f, 0f },
        };
        foreach (float yaw in new[] { -30f, -60f, -90f })
        foreach (float down in new[] { 30f, 45f, 60f })
            rows.Add(yaw, down);
        return rows;
    }

    [Theory]
    [MemberData(nameof(AroundAndBelow))]
    public void AHangingArm_NeverStarts_HoweverTheHeadIsTurned(float yaw, float down)
    {
        var neck = BodySlotLayout.NeckFromHead;
        foreach (float back in new[] { 0f, 25f })
        foreach (float head in new[] { 0f, -75f, -45f, 45f, 75f })
        {
            // The estimated shoulder turns with the head; the body stays behind.
            var palm = Turned(ToThigh, Vector3.UnitY, -back - head);
            var hand = neck + Turned(HangHand - neck, Vector3.UnitY, -head);
            var friend = neck + Turned(Dir(yaw, down) * 2.5f - neck, Vector3.UnitY, -head);
            NeverStarts(friend, _ => (hand, palm));
        }
    }

    [Fact]
    public void AHangingArm_IsStoppedByItsOwnGate()
    {
        var friend = Dir(-60f, 45f) * 2.5f;
        Assert.True(
            PalmReach.FacingDegrees(S, HangHand, ToThigh, friend, false) <= PalmReach.AcquireDegrees
        );
        Assert.True(ReachOut.Stretch(S, HangHand, PalmReach.Arm) >= PalmReach.MinStretch);
        Assert.True(PalmReach.Hangs(S, HangHand, ToThigh));
    }

    [Fact]
    public void ASteepArm_StartsOnceThePalmTurnsDown() =>
        Starts(Dir(0f, 90f) * 2.5f, HangHand, Vector3.Normalize(new Vector3(-1f, -1f, 0f)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnArmSinkingToTheHang_EndsOnlyAnUncaughtReach(bool caught)
    {
        var friend = Dir(-20f, 45f) * 3f;
        foreach (bool left in Sides)
        {
            var sim = new Sim(left).Started(friend, caught);
            bool kept = sim.For(1.5f, () => sim.Frame(HangHand, ToThigh, friend, catches: caught));
            Assert.Equal(caught, kept);
            Assert.Equal(caught, sim.Reach.On);
        }
    }

    // ---- moving arms ----

    [Theory]
    [InlineData(25f)]
    [InlineData(40f)]
    public void AnArmSwing_NeverStarts(float degrees)
    {
        foreach (float yaw in new[] { -60f, -30f, 0f })
        foreach (float down in new[] { 0f, 30f, 60f })
            NeverStarts(
                Dir(yaw, down) * 2.5f,
                t =>
                    (
                        S + Turned(HangHand - S, Vector3.UnitX, degrees * MathF.Sin(MathF.Tau * t)),
                        ToThigh
                    ),
                seconds: 3f
            );
    }

    [Theory]
    [InlineData(0.10f, 1.5f, false)]
    [InlineData(0.20f, 1.5f, false)]
    [InlineData(0.30f, 2f, false)]
    [InlineData(0.10f, 1f, true)] // accepted: a slow, small straight-arm wave is the same pose
    public void AWave_StartsOnlySlowAndSmall(float metres, float hz, bool starts)
    {
        var friend = Dir(0f, 5f) * 3f;
        var toward = PalmOff(friend, 0f);
        foreach (bool left in Sides)
        {
            float at = StartsAt(
                left,
                friend,
                t =>
                    (
                        S
                            + toward * 0.55f
                            + Vector3.UnitX * (metres * MathF.Sin(MathF.Tau * hz * t)),
                        toward
                    ),
                seconds: 4f
            );
            Assert.True(starts == at >= 0f, $"left {left}: on at {at}");
        }
    }

    // ---- accepted poses, pinned ----

    [Theory]
    [InlineData(15f, false)]
    [InlineData(30f, true)]
    [InlineData(50f, true)]
    public void ARelaxedForearm_RolledHalfDown_ReachesAFriendBelow(float down, bool starts)
    {
        var palm = Vector3.Normalize(new Vector3(-1f, -1f, 0f));
        foreach (bool left in Sides)
        {
            float at = StartsAt(
                left,
                Dir(0f, down) * 2.5f,
                _ => (new Vector3(0.2f, -0.5f, 0.35f), palm)
            );
            Assert.True(starts == at >= 0f, $"left {left}: on at {at}");
        }
    }

    [Theory]
    [InlineData(20f)]
    [InlineData(32f)]
    public void AThumbUp_ToedOutPastTheFriend_Reaches(float toedOut) =>
        Starts(S + Vector3.UnitZ * 3f, S + new Vector3(0f, -0.1f, 0.49f), Inward(toedOut));

    // ---- the fist and holding ----

    [Fact]
    public void AFistClosedInsideTheDwell_NeverTurnsItOn()
    {
        var friend = Dir(0f, 5f) * 3f;
        foreach (bool left in Sides)
        {
            var sim = new Sim(left);
            for (int i = 0; i < 90; i++)
            {
                float grip = i / Hz < 0.1f ? 0f : 1f;
                sim.Frame(ArmTo(friend), PalmOff(friend, 45f), friend, grip);
                Assert.False(sim.Reach.On);
            }
        }
    }

    [Fact]
    public void AFistAfterTheDwell_AndOpeningIt_KeepItOn()
    {
        var friend = Dir(0f, 5f) * 3f;
        foreach (bool left in Sides)
        {
            var sim = new Sim(left);
            void Hold(float grip) =>
                sim.Frame(ArmTo(friend), PalmOff(friend, 45f), friend, grip, speed: 0f);
            sim.For(0.2f, () => Hold(0f));
            Assert.True(sim.Reach.On);
            Assert.True(sim.For(0.4f, () => Hold(1f)));
            Assert.True(sim.For(0.4f, () => Hold(0f)));
        }
    }

    [Theory]
    [InlineData(0.51f, true)]
    [InlineData(0.49f, false)] // drawn back
    public void AFastHand_HoldsDownToTheExitStretch(float stretch, bool holds)
    {
        var friend = Dir(0f, 0f) * 3f;
        foreach (bool left in Sides)
        {
            var sim = new Sim(left).Started(friend);
            Assert.Equal(
                holds,
                sim.For(
                    0.5f,
                    () => sim.Frame(ArmTo(friend, stretch), PalmOff(friend, 0f), friend, speed: 2f)
                )
            );
        }
    }

    [Theory]
    [InlineData(false, 85f, true)]
    [InlineData(false, 95f, false)]
    [InlineData(true, 115f, true)]
    [InlineData(true, 125f, false)]
    public void ThePalm_MayDriftFurtherOnACaughtFriend(bool caught, float off, bool holds)
    {
        var friend = Dir(0f, 0f) * 3f;
        foreach (bool left in Sides)
        {
            var sim = new Sim(left).Started(friend, caught);
            Assert.Equal(
                holds,
                sim.For(
                    0.5f,
                    () => sim.Frame(ArmTo(friend), PalmOff(friend, off), friend, catches: caught)
                )
            );
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SomethingAtTheHand_EndsOnlyAnUncaughtReach(bool caught)
    {
        var friend = Dir(0f, 0f) * 3f;
        foreach (bool left in Sides)
        {
            var sim = new Sim(left).Started(friend, caught);
            Assert.Equal(
                caught,
                sim.For(
                    0.5f,
                    () =>
                        sim.Frame(
                            ArmTo(friend),
                            PalmOff(friend, 0f),
                            friend,
                            busy: true,
                            catches: caught
                        )
                )
            );
        }
    }

    [Theory]
    [InlineData(0.3f, true)]
    [InlineData(0.9f, true)]
    [InlineData(1.1f, false)]
    public void AFriendWhoNeedsNoHelp_IsKeptForTheGrace(float seconds, bool holds)
    {
        var friend = Dir(0f, 0f) * 3f;
        foreach (bool left in Sides)
        {
            var sim = new Sim(left).Started(friend);
            Assert.Equal(
                holds,
                sim.For(
                    seconds,
                    () => sim.Frame(ArmTo(friend), PalmOff(friend, 0f), friend, helpable: false)
                )
            );
        }
    }

    // ---- the catch ----

    public enum After
    {
        HangingArm,
        ItemAtTheHand,
        PalmOff,
        PalmOn,
    }

    [Theory]
    [InlineData(After.HangingArm, true)]
    [InlineData(After.ItemAtTheHand, true)]
    [InlineData(After.PalmOff, true)]
    [InlineData(After.PalmOn, false)]
    public void ACatch_LapsesASecondAfterTheLast(After after, bool ends)
    {
        var friend = Dir(-20f, 45f) * 3f;
        var hand = after == After.HangingArm ? HangHand : ArmTo(friend);
        var palm = after switch
        {
            After.HangingArm => ToThigh,
            After.PalmOff => PalmOff(friend, 100f),
            _ => PalmOff(friend, 0f),
        };
        foreach (bool left in Sides)
        {
            var sim = new Sim(left);
            Assert.False(sim.Reach.Caught);
            sim.For(1f, () => sim.Frame(ArmTo(friend), PalmOff(friend, 0f), friend, catches: true));
            float last = sim.Now;
            Assert.True(sim.For(0.3f, () => sim.Frame(ArmTo(friend), PalmOff(friend, 0f), friend)));
            float? endedAt = null;
            sim.For(
                10f,
                () =>
                {
                    sim.Frame(hand, palm, friend, busy: after == After.ItemAtTheHand);
                    if (!sim.Reach.On)
                        endedAt ??= sim.Now - last;
                }
            );
            if (ends)
                Assert.InRange(Assert.NotNull(endedAt), 0.99f, 1.03f);
            else
                Assert.Null(endedAt);
        }
    }

    [Fact]
    public void Catch_IsTheFirstOncePerReach()
    {
        var reach = new PalmReach();
        Assert.False(reach.Holds(0f));
        Assert.True(reach.Catch(1f));
        Assert.False(reach.Catch(1.1f));
        Assert.False(reach.Holds(2.2f));
        Assert.True(reach.Caught);
        // The look came back: held again, the same reach.
        Assert.False(reach.Catch(3f));
        Assert.True(reach.Holds(3f));
        reach.Reset();
        Assert.True(reach.Caught);
        reach.Release();
        Assert.False(reach.Caught);
        Assert.True(reach.Catch(4f));
    }

    [Fact]
    public void ANewPick_IsNotCaught()
    {
        var friend = Dir(0f, 0f) * 3f;
        var sim = new Sim(left: false).Started(friend, catches: true);
        Assert.True(sim.Reach.Caught);
        sim.For(0.1f, () => sim.Frame(HangHand, PalmOff(friend, 180f), friend));
        Assert.Equal(-1, sim.Reach.Friend);
        sim.Started(friend);
        Assert.False(sim.Reach.Caught);
        Assert.True(sim.Reach.Catch(sim.Now));
    }

    [Theory]
    [InlineData(100f, false)]
    [InlineData(60f, true)]
    public void ASecondFriend_GetsTheStartRuleAndTheirOwnDwell(float palmOff, bool picked)
    {
        var second = Dir(0f, 0f) * 3f;
        foreach (bool left in Sides)
        {
            var sim = new Sim(left).Started(second, catches: true);
            var reach = sim.Reach;
            var shoulder = Side(S, left);
            var hand = Side(ArmTo(second), left);
            var palm = Side(PalmOff(second, palmOff), left);
            float from = sim.Now + 1f / Hz;
            for (int i = 0; i < 45; i++)
            {
                float now = from + i / Hz;
                reach.Begin();
                reach.Offer(
                    2,
                    PalmReach.FacingDegrees(shoulder, hand, palm, Side(second, left), false),
                    inRange: true,
                    helpable: true,
                    now
                );
                reach.Step(shoulder, hand, palm, open: true, 0f, busy: false, now);
                Assert.Equal(picked ? 2 : -1, reach.Friend);
                Assert.Equal(picked && i >= 14, reach.On);
                if (picked)
                    Assert.False(reach.Holds(now));
            }
        }
    }

    // ---- the pure rules ----

    [Theory]
    [InlineData(0f, true)]
    [InlineData(0.9f, true)]
    [InlineData(1f, true)]
    [InlineData(1.1f, false)]
    public void InTrouble_LastsASecondAfterTheLastHelpableStep(float since, bool expect)
    {
        Assert.Equal(expect, PalmReach.InTrouble(0f, since));
        // Helpable again: at once.
        Assert.True(PalmReach.InTrouble(since, since));
    }

    [Fact]
    public void MayBeBusy_AsksOnlyForAnArmThatCouldReach()
    {
        var friend = Dir(0f, 0f) * 3f;
        Assert.True(PalmReach.MayBeBusy(S, ArmTo(friend), PalmOff(friend, 0f)));
        Assert.False(PalmReach.MayBeBusy(S, HangHand, ToThigh));
        Assert.False(PalmReach.MayBeBusy(S, new Vector3(0.1f, -0.45f, 0.2f), ToThigh));
    }

    [Fact]
    public void WouldStart_TellsAPalmHeldOutFromHandsAtRest()
    {
        // The training island's friend, 2.4 m ahead. Seated or standing, the hands rest the same way under the eye.
        var friend = new Vector3(0f, -0.6f, 2.4f);
        var ahead = new Vector3(0.2f, -0.55f, 0.35f);
        var thigh = new Vector3(0.2f, -0.75f, 0.3f);
        var inward = -Vector3.UnitX;
        var down = -Vector3.UnitY;
        foreach (bool left in Sides)
        {
            Assert.True(Starts(ArmTo(friend), PalmOff(friend, 0f)));
            Assert.True(Starts(ArmTo(friend), PalmOff(friend, 60f)));
            Assert.False(Starts(ahead, inward));
            Assert.False(Starts(ahead, down));
            Assert.False(Starts(thigh, inward));
            Assert.False(Starts(thigh, down));
            Assert.False(Starts(HangHand, ToThigh));
            Assert.True(PalmReach.MayBeBusy(S, thigh, down));

            bool Starts(Vector3 hand, Vector3 palm) =>
                PalmReach.WouldStart(
                    Side(S, left),
                    Side(hand, left),
                    Side(palm, left),
                    PalmReach.FacingDegrees(
                        Side(S, left),
                        Side(hand, left),
                        Side(palm, left),
                        Side(friend, left),
                        caught: false
                    )
                );
        }
    }

    [Fact]
    public void FacingDegrees_AZeroLengthLegFacesNobody()
    {
        TestUtil.Near(180f, PalmReach.FacingDegrees(S, S, Vector3.UnitZ, Vector3.UnitZ, false));
        TestUtil.Near(180f, PalmReach.FacingDegrees(S, Vector3.UnitZ, Vector3.UnitZ, S, false));
    }

    [Theory]
    // off: never
    [InlineData(false, false, true, 0f, false, false)]
    [InlineData(false, true, true, 0f, false, false)]
    // standing: any fist but an uncaught gesture's
    [InlineData(true, false, true, 0f, true, false)]
    [InlineData(true, true, true, 0f, true, true)]
    [InlineData(true, false, true, 0f, false, true)]
    [InlineData(true, true, true, 0f, false, true)]
    // the ground flag down: a dropped step still holds them, a fall is the wall catch's
    [InlineData(true, true, false, 0f, false, true)]
    [InlineData(true, true, false, 0.02f, false, true)]
    [InlineData(true, true, false, 0.2f, false, true)]
    [InlineData(true, true, false, 0.21f, false, false)]
    [InlineData(true, true, false, 1f, false, false)]
    [InlineData(true, false, false, 0f, false, true)]
    [InlineData(true, false, false, 0.02f, false, true)]
    [InlineData(true, false, false, 0.2f, false, true)]
    [InlineData(true, false, false, 0.21f, false, false)]
    [InlineData(true, false, false, 1f, false, false)]
    public void TakesClench_Table(
        bool on,
        bool caught,
        bool grounded,
        float sinceGrounded,
        bool gesture,
        bool expect
    ) => Assert.Equal(expect, PalmReach.TakesClench(on, caught, grounded, sinceGrounded, gesture));
}

public class ReachCueTests
{
    const float Dt = 1f / 90f;

    readonly ReachCue cue = new();
    float now = 20f;

    /// <summary>How often the cue played while that reason stood for so long.</summary>
    int Plays(DenyReason why, float seconds, int who = 1)
    {
        int plays = 0;
        for (int n = (int)MathF.Round(seconds / Dt); n > 0; n--)
        {
            now += Dt;
            if (cue.Step(who, why, Dt, now))
                plays++;
        }
        return plays;
    }

    [Fact]
    public void PlaysOnce_AfterItsWait()
    {
        cue.Begin();
        Assert.Equal(0, Plays(DenyReason.OutOfReach, 0.38f));
        Assert.Equal(1, Plays(DenyReason.OutOfReach, 0.04f));
        Assert.Equal(0, Plays(DenyReason.OutOfReach, 20f));
    }

    [Fact]
    public void AMomentWithoutTheReason_RestartsTheWait()
    {
        cue.Begin();
        Assert.Equal(0, Plays(DenyReason.OutOfReach, 0.3f));
        Assert.Equal(0, Plays(DenyReason.None, 0.02f));
        Assert.Equal(0, Plays(DenyReason.OutOfReach, 0.38f));
        Assert.Equal(1, Plays(DenyReason.OutOfReach, 0.04f));
    }

    [Fact]
    public void AStanceThatKeepsAsking_HearsItOnce()
    {
        cue.Begin();
        Assert.Equal(1, Plays(DenyReason.OutOfReach, 1f));
        Plays(DenyReason.None, 2f);
        cue.Begin();
        Assert.Equal(0, Plays(DenyReason.OutOfReach, 1f));
        // Every 8 s for over a minute: a fixed 10 s wait plays again here.
        for (int i = 0; i < 8; i++)
        {
            Plays(DenyReason.None, 7f);
            cue.Begin();
            Assert.Equal(0, Plays(DenyReason.OutOfReach, 1f));
        }
        Plays(DenyReason.None, 10.5f);
        cue.Begin();
        Assert.Equal(1, Plays(DenyReason.OutOfReach, 1f));
    }

    [Fact]
    public void ASecondReason_WaitsForTheNextReach()
    {
        cue.Begin();
        Assert.Equal(1, Plays(DenyReason.OutOfReach, 0.6f));
        Assert.Equal(0, Plays(DenyReason.WrongAngle, 0.6f));
        cue.Begin();
        Assert.Equal(0, Plays(DenyReason.WrongAngle, 0.38f));
        Assert.Equal(1, Plays(DenyReason.WrongAngle, 0.04f));
    }

    [Fact]
    public void AnotherFriend_IsTold()
    {
        cue.Begin();
        Assert.Equal(1, Plays(DenyReason.OutOfReach, 0.6f));
        cue.Begin();
        Assert.Equal(0, Plays(DenyReason.OutOfReach, 0.38f, who: 2));
        Assert.Equal(1, Plays(DenyReason.OutOfReach, 0.04f, who: 2));
    }

    [Fact]
    public void Reset_PlaysAgain()
    {
        cue.Begin();
        Assert.Equal(1, Plays(DenyReason.OutOfReach, 0.6f));
        cue.Reset();
        Assert.Equal(0, Plays(DenyReason.OutOfReach, 0.38f));
        Assert.Equal(1, Plays(DenyReason.OutOfReach, 0.04f));
    }
}
