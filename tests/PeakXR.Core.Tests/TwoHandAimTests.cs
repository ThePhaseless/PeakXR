namespace PeakXR.Core.Tests;

public class TwoHandAimTests
{
    static readonly Vector3 Hold = new(0f, 1f, 0f);

    [Fact]
    public void SupportAlongTheBarrel_LeavesTheHoldAlone()
    {
        var rot = UnityQuat.Euler(0f, 20f, 0f);
        var barrel = UnityQuat.Rotate(rot, Vector3.UnitZ);
        var turned = GripMath.TwoHandAim(rot, barrel, Hold, Hold + barrel * 0.4f, 0.15f);
        TestUtil.SameRotation(rot, turned, 0.5f);
    }

    [Fact]
    public void SupportOffToTheSide_TurnsTheBarrelOntoTheHands()
    {
        var turned = GripMath.TwoHandAim(
            Quaternion.Identity,
            Vector3.UnitZ,
            Hold,
            Hold + new Vector3(0.3f, 0f, 0.3f),
            0.15f
        );
        var barrel = UnityQuat.Rotate(turned, Vector3.UnitZ);
        TestUtil.Near(Vector3.Normalize(new Vector3(1f, 0f, 1f)), barrel, 1e-3f);
    }

    [Fact]
    public void SupportBehind_OrTooClose_NeverFlipsTheBarrel()
    {
        var behind = GripMath.TwoHandAim(
            Quaternion.Identity,
            Vector3.UnitZ,
            Hold,
            Hold - new Vector3(0f, 0f, 0.4f),
            0.15f
        );
        TestUtil.Near(Vector3.UnitZ, UnityQuat.Rotate(behind, Vector3.UnitZ), 1e-3f);
        var close = GripMath.TwoHandAim(
            Quaternion.Identity,
            Vector3.UnitZ,
            Hold,
            Hold + new Vector3(0.1f, 0f, 0f),
            0.15f
        );
        TestUtil.SameRotation(Quaternion.Identity, close, 0.5f);
    }

    const float Sep = 0.15f;
    const float Settled = 10f;

    /// <summary>A support hand <paramref name="dist"/> metres off the main one, <paramref name="deg"/> off the barrel
    /// (+Z) toward <paramref name="side"/> (+1 right, -1 left).</summary>
    static Vector3 Support(float deg, float dist = 0.3f, float side = 1f) =>
        Hold
        + dist
            * new Vector3(
                side * MathF.Sin(deg * UnityQuat.Deg2Rad),
                0f,
                MathF.Cos(deg * UnityQuat.Deg2Rad)
            );

    /// <summary>The barrel's angle right of +Z, degrees.</summary>
    static float Yaw(Quaternion rot)
    {
        var b = UnityQuat.Rotate(rot, Vector3.UnitZ);
        return MathF.Atan2(b.X, b.Z) * UnityQuat.Rad2Deg;
    }

    static float Aim(AimMath.LauncherAim aim, Vector3 support, float now) =>
        Yaw(aim.Turn(Quaternion.Identity, Hold, support, Sep, now));

    /// <summary>The aim after the switch the first call makes has eased out.</summary>
    static float Rest(AimMath.LauncherAim aim, Vector3 support, float now = 0f)
    {
        Aim(aim, support, now);
        return Aim(aim, support, now + Settled);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    public void Launcher_SupportAhead_LiesAlongTheHands(float side)
    {
        TestUtil.Near(side * 30f, Rest(new(), Support(30f, side: side)), 0.1f);
    }

    [Theory]
    [InlineData(60f, 0.3f)] // beside, ahead of the fist
    [InlineData(85f, 0.3f)] // beside the stock (a RopeShooter's or ChainShooter's Hand_L)
    [InlineData(97f, 0.3f)]
    [InlineData(180f, 0.3f)] // behind
    [InlineData(10f, 0.14f)] // ahead, too close
    public void Launcher_SupportBesideBehindOrClose_PointsWhereTheMainHandPoints(
        float deg,
        float dist
    )
    {
        TestUtil.Near(0f, Rest(new(), Support(deg, dist)), 0.1f);
        TestUtil.Near(0f, Rest(new(), Support(deg, dist, -1f)), 0.1f);
    }

    [Fact]
    public void Launcher_TurnsWithTheMainHand()
    {
        var aim = new AimMath.LauncherAim();
        var rot = UnityQuat.Euler(20f, 70f, 40f);
        var ahead = Hold + UnityQuat.Rotate(rot, Support(30f) - Hold);
        aim.Turn(rot, Hold, ahead, Sep, 0f);
        var turned = aim.Turn(rot, Hold, ahead, Sep, Settled);
        TestUtil.Near(
            Vector3.Normalize(ahead - Hold),
            UnityQuat.Rotate(turned, Vector3.UnitZ),
            1e-3f
        );
        TestUtil.SameRotation(
            GripMath.TwoHandAim(rot, UnityQuat.Rotate(rot, Vector3.UnitZ), Hold, ahead, Sep),
            turned,
            0.1f
        );
    }

    [Fact]
    public void Launcher_SwitchIsTimed_NotCounted()
    {
        var aim = new AimMath.LauncherAim();
        for (int i = 0; i < 50; i++)
            TestUtil.Near(0f, Aim(aim, Support(30f), 1f), 0.1f);
        float half = Aim(aim, Support(30f), 1f + HoldHands.EaseSeconds / 2f);
        Assert.InRange(half, 5f, 25f);
        TestUtil.Near(half, Aim(aim, Support(30f), 1f + HoldHands.EaseSeconds / 2f), 0.1f);
        TestUtil.Near(30f, Aim(aim, Support(30f), 1f + HoldHands.EaseSeconds), 0.1f);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    public void Launcher_SupportCarriedRoundTheFist_NeverJumps(float side)
    {
        const float tick = 1f / 90f;
        var aim = new AimMath.LauncherAim();
        float now = Settled;
        float last = Rest(aim, Support(0f));
        // From ahead past the edge of the cone to behind the fist and back, 360 degrees a second.
        for (float path = 0f; path <= 360f; path += 4f)
        {
            now += tick;
            float yaw = Aim(aim, Support(path <= 180f ? path : 360f - path, side: side), now);
            Assert.InRange(MathF.Abs(yaw - last), 0f, 8f);
            last = yaw;
        }
        // In and out through the minimum separation, across the barrel's side.
        Rest(aim, Support(40f, 0.2f, side), now);
        now += Settled;
        last = Aim(aim, Support(40f, 0.2f, side), now);
        for (int i = 0; i < 40; i++)
        {
            now += tick;
            float yaw = Aim(aim, Support(40f, i % 20 < 10 ? 0.14f : 0.16f, side), now);
            Assert.InRange(MathF.Abs(yaw - last), 0f, 8f);
            last = yaw;
        }
    }

    [Fact]
    public void Launcher_EdgeOfTheCone_HoldsItsSide()
    {
        var on = new AimMath.LauncherAim();
        Rest(on, Support(44f));
        TestUtil.Near(47f, Aim(on, Support(47f), 2f * Settled), 0.1f);
        TestUtil.Near(0f, Rest(on, Support(51f), 3f * Settled), 0.1f);
        TestUtil.Near(0f, Rest(on, Support(47f), 5f * Settled), 0.1f);
    }

    [Fact]
    public void Launcher_Reset_StartsOnTheHeldBarrel()
    {
        var aim = new AimMath.LauncherAim();
        Rest(aim, Support(30f));
        aim.Reset();
        TestUtil.Near(0f, Aim(aim, Support(30f), 2f * Settled), 0.1f);
        TestUtil.Near(30f, Aim(aim, Support(30f), 3f * Settled), 0.1f);
    }
}
