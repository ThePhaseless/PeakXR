namespace PeakXR.Core.Tests;

public class LookDownLockTests
{
    // A standing step: free, nothing used or aimed, the head ray's hit as given. Distances assume a 1.6 m eye, the
    // tall end; PEAK's measured eye is 1.17-1.48 m over the feet (the rig cases below).
    static LookDownInputs Look(
        float pitch,
        float ground,
        float drop,
        bool free = true,
        bool itemInUse = false,
        float aimPitch = float.NaN
    ) =>
        new()
        {
            Free = free,
            ItemInUse = itemInUse,
            AimPitchDeg = aimPitch,
            PitchDeg = pitch,
            GroundDistance = ground,
            GroundDrop = drop,
        };

    // The belt look at the natural pitch over flat ground: 40 degrees meets the ground 1.9 m ahead.
    static LookDownInputs Belt(bool itemInUse = false, float aimPitch = float.NaN) =>
        Look(40f, 1.9f, 0f, itemInUse: itemInUse, aimPitch: aimPitch);

    static LookDownLock Locked()
    {
        var l = new LookDownLock();
        Assert.True(l.Update(Belt()));
        return l;
    }

    static void AssertOn(LookDownLock l, LookDownInputs i)
    {
        Assert.True(l.Update(i));
        Assert.True(l.Locked);
        Assert.Null(l.Why);
    }

    static void AssertOff(LookDownLock l, LookDownInputs i, string why)
    {
        Assert.False(l.Update(i));
        Assert.False(l.Locked);
        Assert.Equal(why, l.Why);
    }

    [Fact]
    public void BeltLook_AtTheNaturalPitch_Locks() => AssertOn(new LookDownLock(), Belt());

    [Fact]
    public void DeepLook_AtTheFeet_Locks() => AssertOn(new LookDownLock(), Look(75f, 0.43f, 0f));

    [Fact]
    public void OnceLocked_TheGazeMayWander()
    {
        var l = Locked();
        AssertOn(l, Look(50f, float.PositiveInfinity, float.PositiveInfinity));
    }

    [Fact]
    public void GroundFarAhead_UnderTheEntryPitch_IsPitch() =>
        AssertOff(new LookDownLock(), Look(30f, 2.8f, 0f), LookDownLock.Pitch);

    [Theory]
    [InlineData(45f)]
    [InlineData(65f)]
    [InlineData(75f)]
    public void CliffFromTheEdge_IsDrop(float pitch) =>
        AssertOff(new LookDownLock(), Look(pitch, 1f, 1.7f), LookDownLock.Drop);

    [Fact]
    public void NoHit_IsDrop() =>
        AssertOff(
            new LookDownLock(),
            Look(45f, float.PositiveInfinity, float.PositiveInfinity),
            LookDownLock.Drop
        );

    [Fact]
    public void NaNDrop_IsDrop() =>
        AssertOff(new LookDownLock(), Look(45f, 1f, float.NaN), LookDownLock.Drop);

    [Fact]
    public void Downhill30_LookingDownTheSlope_IsFar() =>
        AssertOff(new LookDownLock(), Look(45f, 3.8f, 0f), LookDownLock.Far);

    [Fact]
    public void Downhill30_DeepLook_Locks() =>
        AssertOn(new LookDownLock(), Look(70f, 0.74f, 0.01f));

    // A short eye looks at nearer ground: 1.45 m at 35 degrees over flat ground meets it 2.07 m ahead.
    [Fact]
    public void EntryPitch_WithPeaksEye_Locks() =>
        AssertOn(new LookDownLock(), Look(35f, 2.07f, 0f));

    // Rig run 1, beach: looks down the falling beach (vr.45b, vr.273, the vr.45c slope) took the lock with the hit
    // 2.31-2.49 m out, so the reach must not shrink with the eye height.
    [Theory]
    [InlineData(40.5f, 2.31f, 0f)]
    [InlineData(41.5f, 2.49f, 0f)]
    [InlineData(44.8f, 2.39f, 0f)]
    [InlineData(50.6f, 2.42f, -0.19f)]
    public void FallingBeachLook_FromTheRig_Locks(float pitch, float ground, float drop) =>
        AssertOn(new LookDownLock(), Look(pitch, ground, drop));

    [Fact]
    public void GroundJustPastTheReach_IsFar() =>
        AssertOff(new LookDownLock(), Look(45f, 2.6f, 0f), LookDownLock.Far);

    [Fact]
    public void NaNGround_IsFar() =>
        AssertOff(new LookDownLock(), Look(45f, float.NaN, 0f), LookDownLock.Far);

    [Fact]
    public void HitAboveTheFeetPlane_Locks() =>
        AssertOn(new LookDownLock(), Look(40f, 1.2f, -0.4f));

    [Fact]
    public void DownhillStickWalk_IsNotFree() =>
        AssertOff(new LookDownLock(), Look(70f, 0.74f, 0f, free: false), LookDownLock.NotFree);

    [Fact]
    public void HeldLock_ReleasesOnTheFirstNotFreeStep()
    {
        var l = new LookDownLock();
        AssertOn(l, Look(70f, 0.74f, 0f));
        AssertOff(l, Look(70f, 0.74f, 0f, free: false), LookDownLock.NotFree);
    }

    [Fact]
    public void StancePush_LapsesAndReArms()
    {
        var l = new LookDownLock();
        AssertOn(l, Look(70f, 0.74f, 0f));
        // The push step: the ray is not cast (plugin), so both distances are +inf.
        AssertOff(
            l,
            Look(70f, float.PositiveInfinity, float.PositiveInfinity, free: false),
            LookDownLock.NotFree
        );
        AssertOn(l, Look(70f, 0.74f, 0f));
    }

    [Fact]
    public void ItemInUse_Refuses() =>
        AssertOff(new LookDownLock(), Belt(itemInUse: true), LookDownLock.ItemInUse);

    [Fact]
    public void ItemInUse_ReleasesAHeldLock()
    {
        var l = Locked();
        AssertOff(l, Belt(itemInUse: true), LookDownLock.ItemInUse);
    }

    // The plugin maps climbingSpikeCastProgress > 0 (hammering a piton from the belt) to ItemInUse.
    [Fact]
    public void PitonCastFromTheBelt_IsItemInUse() =>
        AssertOff(new LookDownLock(), Belt(itemInUse: true), LookDownLock.ItemInUse);

    [Fact]
    public void AimingDown_Refuses() =>
        AssertOff(new LookDownLock(), Belt(aimPitch: 50f), LookDownLock.Aiming);

    [Fact]
    public void LauncherHeldLevel_Locks() => AssertOn(new LookDownLock(), Belt(aimPitch: 20f));

    [Fact]
    public void FingerOffTheTrigger_Locks() =>
        AssertOn(new LookDownLock(), Belt(aimPitch: float.NaN));

    [Fact]
    public void AimingDown_ReleasesAHeldLock_AndTheLookReArms()
    {
        var l = Locked();
        AssertOff(l, Belt(aimPitch: 50f), LookDownLock.Aiming);
        AssertOn(l, Belt());
    }

    [Fact]
    public void Hysteresis_HoldsTo25_AndNeeds35Again()
    {
        var l = Locked();
        // While locked the ray is not cast (plugin): only the pitch releases.
        AssertOn(l, Look(26f, float.PositiveInfinity, float.PositiveInfinity));
        AssertOff(
            l,
            Look(24f, float.PositiveInfinity, float.PositiveInfinity),
            LookDownLock.HeadUp
        );
        AssertOff(l, Look(30f, 1.9f, 0f), LookDownLock.Pitch);
        AssertOn(l, Belt());
    }

    [Fact]
    public void NaNPitch_ReleasesAHeldLock()
    {
        var l = Locked();
        AssertOff(l, Look(float.NaN, 1.9f, 0f), LookDownLock.HeadUp);
    }

    [Fact]
    public void Reset_ClearsTheLock()
    {
        var l = Locked();
        l.Reset();
        Assert.False(l.Locked);
        Assert.Null(l.Why);
    }
}
