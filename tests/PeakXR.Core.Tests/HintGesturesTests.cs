using System.Linq;

namespace PeakXR.Core.Tests;

public class HeldHintTests
{
    private const float Dt = 0.1f;

    private static float Seconds(HeldHint hint, bool inView, float upTo = 30f)
    {
        float t = 0f;
        for (; hint.Visible && t < upTo; t += Dt)
            hint.Update(false, inView, false, Dt);
        return t;
    }

    [Fact]
    public void Taken_ShowsForFourSecondsInView_OncePerItem()
    {
        var hint = new HeldHint();
        Assert.False(hint.Update(false, true, false, Dt));
        Assert.True(hint.Update(true, true, false, Dt));
        Assert.Equal(4f, Seconds(hint, inView: true), 0.21f);
        Assert.False(hint.Update(false, true, false, Dt));
        Assert.True(hint.Update(true, true, false, Dt));
    }

    [Fact]
    public void OutOfView_WaitsForTheLook_ButGivesUpAfterTenSeconds()
    {
        var hint = new HeldHint();
        hint.Update(true, false, false, Dt);
        for (float t = 0f; t < 3f; t += Dt)
            Assert.True(hint.Update(false, false, false, Dt));
        Assert.Equal(4f, Seconds(hint, inView: true), 0.21f);

        hint.Update(true, false, false, Dt);
        Assert.Equal(10f, Seconds(hint, inView: false), 0.21f);
    }

    [Fact]
    public void Used_EndsIt()
    {
        var hint = new HeldHint();
        hint.Update(true, true, false, Dt);
        Assert.False(hint.Update(false, true, true, Dt));
        Assert.False(hint.Update(false, true, false, Dt));
    }

    [Fact]
    public void Reset_EndsIt()
    {
        var hint = new HeldHint();
        hint.Update(true, true, false, Dt);
        hint.Reset();
        Assert.False(hint.Update(false, true, false, Dt));
    }
}

public class LidCoachTests
{
    private const float Height = 0.25f;

    public static readonly TheoryData<int, float> Cases =
    [
        .. from fps in new[] { 20, 90, 144 }
        from open in new[] { 0.5f, 2f, 3f, 6f }
        select (fps, open),
    ];

    /// <summary>What <see cref="LidLift"/> and the game do each frame of a lift, with the coach beside them.</summary>
    private sealed class Lift(int fps, float total)
    {
        private readonly LidCoach coach = new();
        private readonly float dt = 1f / fps;
        private float held;
        private bool on;

        public float Time { get; private set; }
        public float OnAt { get; private set; } = float.NaN;
        public int Changes { get; private set; }

        /// <summary>The timer's distance from the lift's cap, as a share of the open time, when the coach came on.</summary>
        public float ShortAt { get; private set; }

        public bool On => on;

        public void Run(float seconds, Func<float, float> riseAt)
        {
            float until = Time + seconds;
            while (Time < until && held < total)
            {
                float rise = riseAt(Time);
                float fraction = LidLift.Fraction(rise, Height);
                bool now = coach.Update(
                    fraction < 1f,
                    LidLift.Waits(held, total, fraction),
                    fraction * Height,
                    dt
                );
                if (now != on)
                    Changes++;
                if (now && float.IsNaN(OnAt))
                    (OnAt, ShortAt) = (Time, fraction - held / total);
                on = now;
                held = LidLift.CapHeldTime(held, total, fraction, dt) + dt;
                Time += dt;
            }
        }
    }

    private static float Tremor(float t) => 0.001f * MathF.Sin(t * 9f * MathF.Tau);

    [Theory]
    [MemberData(nameof(Cases))]
    public void StoppedLift_ComesOnOnceAndStays(int fps, float total)
    {
        foreach (float stop in new[] { 0f, 0.02f })
        foreach (bool shakes in new[] { false, true })
        {
            var lift = new Lift(fps, total);
            // 2 cm up in the first 0.1 s, then still.
            lift.Run(3f, t => stop * MathF.Min(t / 0.1f, 1f) + (shakes ? Tremor(t) : 0f));
            string what = $"stop {stop} shakes {shakes}: on at {lift.OnAt}, {lift.Changes} changes";
            Assert.True(lift.OnAt is >= 0.4f and <= 0.85f, what);
            Assert.True(lift.On && lift.Changes == 1, what);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void HalfALiftAtOnce_WaitsForTheBarToCatchUp(int fps, float total)
    {
        var lift = new Lift(fps, total);
        lift.Run(total + 2f, _ => Height / 2f);
        Assert.True(lift.On && lift.Changes == 1, $"on at {lift.OnAt}, {lift.Changes} changes");
        Assert.True(lift.ShortAt <= LidLift.WaitSlack + 1e-4f, $"{lift.ShortAt} short");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void LiftThatGoesOn_NeverComesOn(int fps, float total)
    {
        // vr.24's own rate.
        var steady = new Lift(fps, total);
        steady.Run(total * 2f, t => MathF.Min(Height * 1.4f / total * t, Height + 0.1f));
        Assert.Equal(0, steady.Changes);

        var quick = new Lift(fps, total);
        quick.Run(total * 2f, t => MathF.Min(t, Height + 0.05f));
        Assert.Equal(0, quick.Changes);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void RisingAgain_EndsItAtThreeCentimetres(int fps, float total)
    {
        var lift = new Lift(fps, total);
        lift.Run(1f, _ => 0.02f);
        Assert.True(lift.On);
        lift.Run(0.2f, _ => 0.045f);
        Assert.True(lift.On);
        lift.Run(0.2f, _ => 0.051f);
        Assert.False(lift.On);
    }

    [Fact]
    public void LettingGo_StartsOver()
    {
        var coach = new LidCoach();
        for (int i = 0; i < 10; i++)
            coach.Update(true, true, 0f, 0.1f);
        Assert.True(coach.On);
        Assert.False(coach.Update(false, true, 0f, 0.1f));
        Assert.False(coach.Update(true, true, 0f, 0.1f));
    }
}

public class ApproachHintTests
{
    private const float Dt = 1f / 90f;

    private static void Move(ApproachHint hint, float from, float to, float seconds)
    {
        for (float t = 0f; t < seconds; t += Dt)
            hint.Update(from + (to - from) * t / seconds, true, Dt);
    }

    [Fact]
    public void AtRest_NeverShows()
    {
        var hint = new ApproachHint();
        for (int i = 0; i < 900; i++)
            Assert.False(hint.Update(0.25f + 0.005f * MathF.Sin(i), true, Dt));
    }

    [Fact]
    public void ComingCloser_Shows_MovingAwayHides()
    {
        var hint = new ApproachHint();
        Move(hint, 0.40f, 0.36f, 0.3f);
        Assert.False(hint.On);
        Move(hint, 0.36f, 0.20f, 0.3f);
        Assert.True(hint.On);
        Move(hint, 0.20f, 0.24f, 0.2f);
        Assert.True(hint.On);
        Move(hint, 0.24f, 0.27f, 0.2f);
        Assert.False(hint.On);
    }

    [Fact]
    public void Stopped_HidesAfterAWhile_AndStaysAwayUntilTheNextApproach()
    {
        var hint = new ApproachHint();
        Move(hint, 0.40f, 0.20f, 0.3f);
        Move(hint, 0.20f, 0.20f, 1.3f);
        Assert.True(hint.On);
        Move(hint, 0.20f, 0.20f, 0.4f);
        Assert.False(hint.On);
        Move(hint, 0.20f, 0.20f, 3f);
        Assert.False(hint.On);
        Move(hint, 0.20f, 0.12f, 0.3f);
        Assert.True(hint.On);
    }

    [Fact]
    public void OutOfRange_HidesAndForgets()
    {
        var hint = new ApproachHint();
        Move(hint, 0.40f, 0.20f, 0.3f);
        Assert.False(hint.Update(0.20f, false, Dt));
        Assert.False(hint.Update(0.20f, true, Dt));
    }
}

public class FriendHintTests
{
    [Fact]
    public void FoodAtRestBesideAFriend_ShowsNothing()
    {
        // Every frame of it is a Hint, which drew the ring on them (the audit's fifth fault).
        var handOver = new HandOver();
        var state = HandOverState.None;
        for (int i = 0; i < 90; i++)
            state = handOver.Update(true, false, true, dt: 1f / 90f, rests: false);
        Assert.Equal(HandOverState.Hint, state);
        Assert.False(FriendHint.Shows(state, offered: false, ownTrigger: false));
    }

    [Theory]
    [InlineData(HandOverState.Hint, true, false, true)]
    [InlineData(HandOverState.Hint, false, true, true)]
    [InlineData(HandOverState.Apply, false, false, true)]
    [InlineData(HandOverState.None, true, true, false)]
    [InlineData(HandOverState.Refuse, true, true, false)]
    [InlineData(HandOverState.Refused, true, true, false)]
    public void Shows_WhenHeldOutOrTheTriggerWouldGoToThem(
        HandOverState state,
        bool offered,
        bool ownTrigger,
        bool shows
    ) => Assert.Equal(shows, FriendHint.Shows(state, offered, ownTrigger));
}
