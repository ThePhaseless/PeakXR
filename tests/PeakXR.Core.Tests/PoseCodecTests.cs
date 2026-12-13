namespace PeakXR.Core.Tests;

public class PoseCodecTests
{
    static PosePacket Full(Random rng)
    {
        return new PosePacket
        {
            Flags =
                PoseFlags.Head
                | PoseFlags.LeftHand
                | PoseFlags.RightHand
                | PoseFlags.Fingers
                | PoseFlags.VrActive,
            Sequence = (ushort)rng.Next(0, 65536),
            HeadPosition = RandPos(rng, 2f),
            HeadRotation = RandRot(rng),
            LeftHandPosition = RandPos(rng, 2f),
            LeftHandRotation = RandRot(rng),
            RightHandPosition = RandPos(rng, 2f),
            RightHandRotation = RandRot(rng),
            LeftFingers = new FingerCurls(
                rng.NextSingle(),
                rng.NextSingle(),
                rng.NextSingle(),
                rng.NextSingle(),
                rng.NextSingle()
            ),
            RightFingers = new FingerCurls(
                rng.NextSingle(),
                rng.NextSingle(),
                rng.NextSingle(),
                rng.NextSingle(),
                rng.NextSingle()
            ),
        };
    }

    static Vector3 RandPos(Random rng, float range) =>
        new(
            (rng.NextSingle() * 2 - 1) * range,
            (rng.NextSingle() * 2 - 1) * range,
            (rng.NextSingle() * 2 - 1) * range
        );

    static Quaternion RandRot(Random rng) =>
        Quaternion.Normalize(
            new Quaternion(
                rng.NextSingle() * 2 - 1,
                rng.NextSingle() * 2 - 1,
                rng.NextSingle() * 2 - 1,
                rng.NextSingle() * 2 - 1
            )
        );

    [Fact]
    public void FullPacket_FitsIn48Bytes()
    {
        Assert.True(PoseCodec.MaxSize <= 48);
        var buf = new byte[PoseCodec.MaxSize];
        int len = PoseCodec.Encode(Full(new Random(3)), buf);
        Assert.Equal(PoseCodec.MaxSize, len);
    }

    [Fact]
    public void RoundTrip_WithinErrorBounds()
    {
        var rng = new Random(7);
        var buf = new byte[PoseCodec.MaxSize];
        float worstPos = 0f,
            worstRot = 0f,
            worstFinger = 0f;
        for (int i = 0; i < 1000; i++)
        {
            var p = Full(rng);
            int len = PoseCodec.Encode(p, buf);
            Assert.True(PoseCodec.Decode(buf, len, out var d));
            Assert.Equal(p.Flags, d.Flags);
            Assert.Equal(p.Sequence, d.Sequence);
            worstPos = MathF.Max(worstPos, Vector3.Distance(p.HeadPosition, d.HeadPosition));
            worstPos = MathF.Max(
                worstPos,
                Vector3.Distance(p.LeftHandPosition, d.LeftHandPosition)
            );
            worstPos = MathF.Max(
                worstPos,
                Vector3.Distance(p.RightHandPosition, d.RightHandPosition)
            );
            worstRot = MathF.Max(worstRot, TestUtil.AngleDeg(p.HeadRotation, d.HeadRotation));
            worstRot = MathF.Max(
                worstRot,
                TestUtil.AngleDeg(p.LeftHandRotation, d.LeftHandRotation)
            );
            worstRot = MathF.Max(
                worstRot,
                TestUtil.AngleDeg(p.RightHandRotation, d.RightHandRotation)
            );
            for (int f = 0; f < FingerCurls.Count; f++)
            {
                worstFinger = MathF.Max(
                    worstFinger,
                    MathF.Abs(p.LeftFingers[f] - d.LeftFingers[f])
                );
                worstFinger = MathF.Max(
                    worstFinger,
                    MathF.Abs(p.RightFingers[f] - d.RightFingers[f])
                );
            }
            TestUtil.Near(1f, d.HeadRotation.Length(), 1e-4f);
        }
        Assert.True(worstPos <= 0.0015f, $"pos error {worstPos}");
        Assert.True(worstRot <= 0.5f, $"rot error {worstRot}");
        Assert.True(worstFinger <= 0.5f / 255f + 1e-6f, $"finger error {worstFinger}");
    }

    [Fact]
    public void Positions_ClampTo32Metres()
    {
        var p = new PosePacket
        {
            Flags = PoseFlags.Head,
            HeadPosition = new Vector3(100f, -100f, 5f),
            HeadRotation = Quaternion.Identity,
        };
        var buf = new byte[PoseCodec.MaxSize];
        int len = PoseCodec.Encode(p, buf);
        Assert.True(PoseCodec.Decode(buf, len, out var d));
        TestUtil.Near(new Vector3(32.767f, -32.767f, 5f), d.HeadPosition, 0.002f);
    }

    [Fact]
    public void AbsentParts_AreOmittedAndDecodeAsDefaults()
    {
        var p = new PosePacket
        {
            Flags = PoseFlags.Head | PoseFlags.Reserved4,
            Sequence = 9,
            HeadPosition = new Vector3(0, 1.6f, 0),
            HeadRotation = Quaternion.Identity,
        };
        var buf = new byte[PoseCodec.MaxSize];
        int len = PoseCodec.Encode(p, buf);
        Assert.Equal(4 + 10, len);
        Assert.True(PoseCodec.Decode(buf, len, out var d));
        Assert.Equal(PoseFlags.Head | PoseFlags.Reserved4, d.Flags);
        Assert.False(d.HasLeftHand);
        Assert.Equal(Quaternion.Identity, d.LeftHandRotation);
        TestUtil.Near(new Vector3(0, 1.6f, 0), d.HeadPosition, 0.001f);
    }

    [Fact]
    public void ReservedBit4_AddsNoPayloadOnAFullPacket()
    {
        var f =
            PoseFlags.Head
            | PoseFlags.LeftHand
            | PoseFlags.RightHand
            | PoseFlags.Fingers
            | PoseFlags.VrActive;
        Assert.Equal(PoseCodec.SizeFor(f), PoseCodec.SizeFor(f | PoseFlags.Reserved4));

        var p = Full(new Random(6));
        var plain = new byte[PoseCodec.MaxSize];
        int plainLen = PoseCodec.Encode(p, plain);

        p.Flags |= PoseFlags.Reserved4;
        var buf = new byte[PoseCodec.MaxSize];
        int len = PoseCodec.Encode(p, buf);

        Assert.Equal(plainLen, len);
        Assert.True(PoseCodec.Decode(buf, len, out var d));
        Assert.Equal(f | PoseFlags.Reserved4, d.Flags);
        TestUtil.Near(p.HeadPosition, d.HeadPosition, 0.001f);
        TestUtil.Near(p.LeftHandPosition, d.LeftHandPosition, 0.001f);
        TestUtil.Near(p.RightHandPosition, d.RightHandPosition, 0.001f);
    }

    [Fact]
    public void HoldFlags_RoundTripWithoutChangingTheLayout()
    {
        var p = Full(new Random(4));
        var plain = new byte[PoseCodec.MaxSize];
        int plainLen = PoseCodec.Encode(p, plain);

        p.Flags |= PoseFlags.ItemInLeftHand | PoseFlags.TwoHandHold;
        var buf = new byte[PoseCodec.MaxSize];
        int len = PoseCodec.Encode(p, buf);

        Assert.Equal(plainLen, len);
        Assert.Equal(
            PoseCodec.SizeFor(PoseFlags.Head),
            PoseCodec.SizeFor(PoseFlags.Head | PoseFlags.ItemInLeftHand | PoseFlags.TwoHandHold)
        );
        // Only the flags byte differs, so a decoder that ignores bits 6 and 7 reads the same pose.
        for (int i = 0; i < len; i++)
            if (i != 1)
                Assert.Equal(plain[i], buf[i]);
        Assert.True(PoseCodec.Decode(buf, len, out var d));
        Assert.True(d.ItemInLeftHand);
        Assert.True(d.TwoHandHold);
        TestUtil.Near(p.RightHandPosition, d.RightHandPosition, 0.001f);
    }

    [Fact]
    public void HoldFlags_DefaultOff()
    {
        var buf = new byte[PoseCodec.MaxSize];
        int len = PoseCodec.Encode(Full(new Random(5)), buf);
        Assert.True(PoseCodec.Decode(buf, len, out var d));
        Assert.False(d.ItemInLeftHand);
        Assert.False(d.TwoHandHold);
    }

    [Fact]
    public void HoldFlags_DoNotChangeTheProtocolVersion()
    {
        // Bits 6 and 7 are additive: version 1 peers keep interoperating (see PoseCodec remarks).
        Assert.Equal(1, PoseCodec.Version);
    }

    [Fact]
    public void Encode_TooSmallBuffer_ReturnsZero()
    {
        Assert.Equal(0, PoseCodec.Encode(Full(new Random(1)), new byte[10]));
        Assert.Equal(0, PoseCodec.Encode(Full(new Random(1)), null));
    }

    [Fact]
    public void Decode_RejectsWrongVersion()
    {
        var buf = new byte[PoseCodec.MaxSize];
        int len = PoseCodec.Encode(Full(new Random(2)), buf);
        buf[0] = PoseCodec.Version + 1;
        Assert.False(PoseCodec.Decode(buf, len, out _));
    }

    [Fact]
    public void Decode_RejectsTruncatedOrNull()
    {
        var buf = new byte[PoseCodec.MaxSize];
        int len = PoseCodec.Encode(Full(new Random(2)), buf);
        Assert.False(PoseCodec.Decode(buf, len - 1, out _));
        Assert.False(PoseCodec.Decode(buf, 3, out _));
        Assert.False(PoseCodec.Decode(null, 10, out _));
        Assert.False(PoseCodec.Decode(buf, buf.Length + 5, out _));
    }

    [Fact]
    public void Decode_RandomBuffers_NeverThrowAndGiveUnitRotations()
    {
        var rng = new Random(11);
        for (int i = 0; i < 500; i++)
        {
            var buf = new byte[rng.Next(0, 64)];
            rng.NextBytes(buf);
            if (buf.Length > 0 && rng.Next(2) == 0)
                buf[0] = PoseCodec.Version;
            if (PoseCodec.Decode(buf, buf.Length, out var d))
            {
                Assert.False(float.IsNaN(d.HeadRotation.W));
                TestUtil.Near(1f, d.HeadRotation.Length(), 1e-3f);
                TestUtil.Near(1f, d.RightHandRotation.Length(), 1e-3f);
            }
        }
    }

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(0, 1, false)]
    [InlineData(5, 5, false)]
    [InlineData(0, 65535, true)]
    [InlineData(10, 65000, true)]
    [InlineData(65000, 10, false)]
    [InlineData(32767, 0, true)]
    [InlineData(32768, 0, false)]
    public void IsNewer_HandlesWraparound(int a, int b, bool expected)
    {
        Assert.Equal(expected, PoseCodec.IsNewer((ushort)a, (ushort)b));
    }
}

public class PoseHoldFlagTests
{
    [Fact]
    public void Differs_WhenOnlyAHoldFlagChanges()
    {
        var a = new PosePacket { Flags = PoseFlags.Head | PoseFlags.VrActive };
        var b = a;
        b.Flags |= PoseFlags.TwoHandHold;
        Assert.True(PoseBlend.Differs(a, b, 0.01f, 1f, 0.05f));
    }

    [Fact]
    public void Lerp_CarriesTheNewerHoldFlags()
    {
        var a = new PosePacket { Flags = PoseFlags.Head };
        var b = new PosePacket { Flags = PoseFlags.Head | PoseFlags.ItemInLeftHand };
        Assert.False(PoseBlend.Lerp(a, b, 0.4f).ItemInLeftHand);
        Assert.True(PoseBlend.Lerp(a, b, 0.6f).ItemInLeftHand);
    }
}

public class PoseAimTests
{
    static PosePacket WithAim() =>
        new()
        {
            Flags = PoseFlags.LeftHand | PoseFlags.RightHand | PoseFlags.VrActive,
            Sequence = 9,
            LeftHandPosition = new Vector3(0.1f, 0.2f, 0.3f),
            LeftHandRotation = Quaternion.Identity,
            RightHandPosition = new Vector3(-0.1f, 0.2f, 0.3f),
            RightHandRotation = Quaternion.Identity,
            HasAim = true,
            LeftAimInGrip = UnityQuat.Euler(52f, 3f, -1f),
            RightAimInGrip = UnityQuat.Euler(41f, -2f, 4f),
        };

    [Fact]
    public void TheAimOffsetsRideAfterTheParts()
    {
        // #26: a modded peer lays a VR player's barrel along that player's real aim, not the grip turned 45 degrees.
        var p = WithAim();
        var buf = new byte[PoseCodec.MaxEncodedSize];
        int len = PoseCodec.Encode(p, buf);
        Assert.Equal(PoseCodec.SizeFor(p.Flags) + PoseCodec.AimSize, len);
        Assert.True(PoseCodec.Decode(buf, len, out var d));
        Assert.True(d.HasAim);
        TestUtil.SameRotation(p.LeftAimInGrip, d.LeftAimInGrip, 0.5f);
        TestUtil.SameRotation(p.RightAimInGrip, d.RightAimInGrip, 0.5f);
        Assert.Equal(p.RightHandPosition, d.RightHandPosition);
    }

    [Fact]
    public void AnOlderReaderTakesThePartsAndSkipsTheAim()
    {
        // Released builds read SizeFor bytes and accept trailing data up to MaxPacketSize.
        var p = WithAim();
        var buf = new byte[PoseCodec.MaxEncodedSize];
        int len = PoseCodec.Encode(p, buf);
        Assert.True(len <= PoseCodec.MaxPacketSize);
        Assert.True(PoseCodec.Decode(buf, PoseCodec.SizeFor(p.Flags), out var d));
        Assert.False(d.HasAim);
        Assert.Equal(p.LeftHandPosition, d.LeftHandPosition);
    }

    [Fact]
    public void NoAimSendsNoExtraBytes()
    {
        var p = WithAim();
        p.HasAim = false;
        var buf = new byte[PoseCodec.MaxEncodedSize];
        Assert.Equal(PoseCodec.SizeFor(p.Flags), PoseCodec.Encode(p, buf));
    }

    [Fact]
    public void ACutShortAimIsIgnored()
    {
        var p = WithAim();
        var buf = new byte[PoseCodec.MaxEncodedSize];
        int len = PoseCodec.Encode(p, buf);
        Assert.True(PoseCodec.Decode(buf, len - 1, out var d));
        Assert.False(d.HasAim);
    }

    [Fact]
    public void ABufferTooSmallForTheAimEncodesNothing() =>
        Assert.Equal(0, PoseCodec.Encode(WithAim(), new byte[PoseCodec.SizeFor(WithAim().Flags)]));
}

/// <summary>Extension bit 2, the pack's hand (#257), against released decoders and bit 1's byte.</summary>
public class PosePackHandTests
{
    static PosePacket Pose(bool aim, byte pack) =>
        new()
        {
            Flags =
                PoseFlags.Head
                | PoseFlags.LeftHand
                | PoseFlags.RightHand
                | PoseFlags.Fingers
                | PoseFlags.VrActive
                | PoseFlags.ItemInLeftHand,
            Sequence = 0x1234,
            HeadPosition = new Vector3(0.05f, 0.7f, 0.1f),
            HeadRotation = UnityQuat.Euler(10f, 20f, 0f),
            LeftHandPosition = new Vector3(-0.3f, 0.4f, 0.35f),
            LeftHandRotation = UnityQuat.Euler(-30f, 45f, 0f),
            RightHandPosition = new Vector3(0.3f, 0.45f, 0.3f),
            RightHandRotation = UnityQuat.Euler(0f, 120f, 90f),
            LeftFingers = new FingerCurls(0f, 0.25f, 0.5f, 0.75f, 1f),
            RightFingers = new FingerCurls(1f, 0.8f, 0.6f, 0.4f, 0.2f),
            HasAim = aim,
            LeftAimInGrip = UnityQuat.Euler(52f, 3f, -1f),
            RightAimInGrip = UnityQuat.Euler(41f, -2f, 4f),
            PackHand = pack,
        };

    // Captured from the encoder before bit 2 existed.
    const string GoldenNoAim =
        "016F34123200BC026400F5F5E9E3D4FE90015E01472E3CD52C01C2012C01FFFEAB3B004080BFFFFFCC996633";
    const string GoldenAim = GoldenNoAim + "01F24DC8F31CAEC7EF";

    static byte[] Encoded(in PosePacket p)
    {
        var buf = new byte[PoseCodec.MaxEncodedSize];
        int len = PoseCodec.Encode(p, buf);
        Assert.NotEqual(0, len);
        Array.Resize(ref buf, len);
        return buf;
    }

    static int Parts => PoseCodec.SizeFor(Pose(false, 0).Flags);

    /// <summary>The 0.1.0+ aim read: bit 0 and the whole aim present, rotations at fixed offsets after the flags byte.</summary>
    static bool ReleasedHasAim(byte[] d, int length, int o) =>
        length >= o + PoseCodec.AimSize && (d[o] & 1) != 0;

    /// <summary>A packet with the parts, then <paramref name="ext"/> bytes as the extension.</summary>
    static byte[] WithExtension(params byte[] ext)
    {
        var parts = Encoded(Pose(false, 0));
        var d = new byte[parts.Length + ext.Length];
        parts.CopyTo(d, 0);
        ext.CopyTo(d, parts.Length);
        return d;
    }

    [Fact]
    public void WithoutAPack_TheBytesAreTheOnesReleasedBuildsSend()
    {
        Assert.Equal(GoldenNoAim, Convert.ToHexString(Encoded(Pose(false, 0))));
        Assert.Equal(GoldenAim, Convert.ToHexString(Encoded(Pose(true, 0))));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AimAndPack_RoundTrip(byte hand)
    {
        var p = Pose(true, hand);
        var d = Encoded(p);
        Assert.Equal(Parts + PoseCodec.AimSize + PoseCodec.PackSize, d.Length);
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.True(r.HasAim);
        TestUtil.SameRotation(p.RightAimInGrip, r.RightAimInGrip, 0.5f);
        Assert.Equal(hand, r.PackHand);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void PackOnly_RoundTripsInTwoBytes(byte hand)
    {
        var d = Encoded(Pose(false, hand));
        Assert.Equal(Parts + 1 + PoseCodec.PackSize, d.Length);
        Assert.Equal(PoseCodec.PackBit, d[Parts]);
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.False(r.HasAim);
        Assert.Equal(Quaternion.Identity, r.LeftAimInGrip);
        Assert.Equal(hand, r.PackHand);
    }

    [Fact]
    public void AReleasedDecoder_ReadsTheSameAimBesideAPack_AndNoAimFromAPackAlone()
    {
        var withPack = Encoded(Pose(true, 2));
        var aimOnly = Encoded(Pose(true, 0));
        Assert.True(withPack.Length <= PoseCodec.MaxPacketSize);
        Assert.True(ReleasedHasAim(withPack, withPack.Length, Parts));
        Assert.Equal(
            aimOnly.AsSpan(Parts + 1, 8).ToArray(),
            withPack.AsSpan(Parts + 1, 8).ToArray()
        );
        Assert.Equal(aimOnly.AsSpan(0, Parts).ToArray(), withPack.AsSpan(0, Parts).ToArray());

        var packOnly = Encoded(Pose(false, 1));
        Assert.False(ReleasedHasAim(packOnly, packOnly.Length, Parts));
    }

    [Fact]
    public void Bits0To2_ThePackByteFollowsTheAimAndTheBit1Byte()
    {
        var ext = new byte[1 + 8 + 2];
        ext[0] = 1 | 2 | 4;
        Encoded(Pose(true, 0)).AsSpan(Parts + 1, 8).CopyTo(ext.AsSpan(1));
        ext[9] = 0x7E; // the bit-1 byte, the chosen grip
        ext[10] = 2;
        var d = WithExtension(ext);
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.True(r.HasAim);
        Assert.Equal(0x7E, r.GripChoice);
        Assert.Equal(2, r.PackHand);
    }

    [Fact]
    public void Bit1AndBit2_ThePackByteIsTheSecond()
    {
        var d = WithExtension(2 | 4, 1, 2);
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.False(r.HasAim);
        Assert.Equal(2, r.PackHand);
    }

    [Fact]
    public void Bit2WithItsByteMissing_GivesNoPack()
    {
        var d = Encoded(Pose(true, 1));
        Assert.True(PoseCodec.Decode(d, d.Length - 1, out var r));
        Assert.True(r.HasAim);
        Assert.Equal(0, r.PackHand);

        var bare = WithExtension(2 | 4, 1);
        Assert.True(PoseCodec.Decode(bare, bare.Length, out r));
        Assert.Equal(0, r.PackHand);
    }

    [Fact]
    public void ACutShortAim_EndsTheExtension()
    {
        var d = WithExtension(1 | 4, 0, 0, 0, 1);
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.False(r.HasAim);
        Assert.Equal(Quaternion.Identity, r.RightAimInGrip);
        Assert.Equal(0, r.PackHand);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(128)]
    [InlineData(255)]
    public void APackValueOtherThan1Or2_DecodesAs0(byte value)
    {
        var d = WithExtension(4, value);
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.Equal(0, r.PackHand);
    }

    [Fact]
    public void TheLongestPacketFitsTheReceiveLimit()
    {
        Assert.True(PoseCodec.MaxEncodedSize <= PoseCodec.MaxPacketSize);
        Assert.Equal(59, PoseCodec.MaxEncodedSize);
        var p = Pose(true, 1);
        p.GripChoice = 1;
        p.HasBend = true;
        p.HasGaze = true;
        p.Gaze = new Vector2(0.2f, -0.1f);
        Assert.Equal(PoseCodec.MaxEncodedSize, Encoded(p).Length);
    }

    [Fact]
    public void DecodeNeverThrowsOnAnyPrefix()
    {
        var p = Pose(true, 2);
        p.GripChoice = -3;
        p.HasGaze = true;
        p.Gaze = new Vector2(-0.3f, 0.25f);
        var d = Encoded(p);
        for (int len = 0; len <= PoseCodec.MaxEncodedSize; len++)
        {
            var ex = Record.Exception(() => PoseCodec.Decode(d, len, out _));
            Assert.Null(ex);
        }
    }
}

public class PoseGripChoiceTests
{
    static PosePacket Hands(bool aim, sbyte grip) =>
        new()
        {
            Flags = PoseFlags.LeftHand | PoseFlags.RightHand | PoseFlags.VrActive,
            Sequence = 12,
            LeftHandPosition = new Vector3(0.1f, 0.2f, 0.3f),
            LeftHandRotation = Quaternion.Identity,
            RightHandPosition = new Vector3(-0.1f, 0.2f, 0.3f),
            RightHandRotation = Quaternion.Identity,
            HasAim = aim,
            LeftAimInGrip = aim ? UnityQuat.Euler(52f, 3f, -1f) : Quaternion.Identity,
            RightAimInGrip = aim ? UnityQuat.Euler(41f, -2f, 4f) : Quaternion.Identity,
            GripChoice = grip,
        };

    /// <summary>The aim read of the build before the grip choice (PoseCodec.Decode as released): the extension byte at
    /// SizeFor, bit 0, then 8 aim bytes; it never looks for bit 1.</summary>
    static bool AimOnlyReader(byte[] data, int length, PoseFlags flags, out byte[] aim)
    {
        int o = PoseCodec.SizeFor(flags);
        bool has = length >= o + PoseCodec.AimSize && (data[o] & 1) != 0;
        aim = has ? data[(o + 1)..(o + PoseCodec.AimSize)] : [];
        return has;
    }

    static (int Len, byte[] Buf) Encode(in PosePacket p)
    {
        var buf = new byte[PoseCodec.MaxEncodedSize];
        return (PoseCodec.Encode(p, buf), buf);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 17)]
    [InlineData(true, -23)]
    [InlineData(false, sbyte.MinValue)]
    [InlineData(true, sbyte.MaxValue)]
    public void RoundTrips_WithAimGripBothOrNeither(bool aim, sbyte grip)
    {
        var p = Hands(aim, grip);
        var (len, buf) = Encode(p);
        int expected =
            PoseCodec.SizeFor(p.Flags)
            + (aim || grip != 0 ? 1 : 0)
            + (aim ? 8 : 0)
            + (grip != 0 ? PoseCodec.GripSize : 0);
        Assert.Equal(expected, len);
        Assert.True(PoseCodec.Decode(buf, len, out var d));
        Assert.Equal(aim, d.HasAim);
        Assert.Equal(grip, d.GripChoice);
        if (aim)
            TestUtil.SameRotation(p.RightAimInGrip, d.RightAimInGrip, 0.5f);
        Assert.Equal(p.RightHandPosition, d.RightHandPosition);
    }

    [Fact]
    public void AGripOnlyPacket_IsTwoBytesLong_AndTheAimOnlyReaderSeesNoAim()
    {
        var p = Hands(aim: false, grip: 5);
        var (len, buf) = Encode(p);
        Assert.Equal(PoseCodec.SizeFor(p.Flags) + 2, len);
        Assert.False(AimOnlyReader(buf, len, p.Flags, out _));
    }

    [Fact]
    public void WithAimAndGrip_TheAimOnlyReaderReadsTheRightAim()
    {
        var both = Hands(aim: true, grip: -4);
        var (len, buf) = Encode(both);
        var (aimLen, aimBuf) = Encode(Hands(aim: true, grip: 0));
        Assert.True(AimOnlyReader(buf, len, both.Flags, out var aim));
        Assert.True(AimOnlyReader(aimBuf, aimLen, both.Flags, out var aimOnly));
        Assert.Equal(aimOnly, aim);
    }

    [Fact]
    public void APreAimPacket_DecodesNoChoice()
    {
        var p = Hands(aim: false, grip: 9);
        var (_, buf) = Encode(p);
        Assert.True(PoseCodec.Decode(buf, PoseCodec.SizeFor(p.Flags), out var d));
        Assert.Equal(0, d.GripChoice);
        Assert.False(d.HasAim);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACutShortGripByte_DecodesNoChoice(bool aim)
    {
        var p = Hands(aim, grip: 9);
        var (len, buf) = Encode(p);
        Assert.True(PoseCodec.Decode(buf, len - 1, out var d));
        Assert.Equal(0, d.GripChoice);
        Assert.Equal(aim, d.HasAim);
    }

    [Fact]
    public void ACutShortAim_DropsTheAimAndTheChoice()
    {
        var p = Hands(aim: true, grip: 9);
        var (_, buf) = Encode(p);
        // Long enough for the grip byte at o + 1 if the aim were skipped, too short for the aim itself.
        Assert.True(PoseCodec.Decode(buf, PoseCodec.SizeFor(p.Flags) + 4, out var d));
        Assert.False(d.HasAim);
        Assert.Equal(0, d.GripChoice);
    }

    [Fact]
    public void TheLongestPacket_FitsWhatReceiversAccept()
    {
        Assert.Equal(
            PoseCodec.MaxSize
                + PoseCodec.AimSize
                + PoseCodec.GripSize
                + PoseCodec.PackSize
                + PoseCodec.GazeSize
                + PoseCodec.BendSize,
            PoseCodec.MaxEncodedSize
        );
        Assert.True(PoseCodec.MaxEncodedSize <= PoseCodec.MaxPacketSize);
        var p = Hands(aim: true, grip: 1);
        p.PackHand = 2;
        p.HasGaze = true;
        p.Gaze = new Vector2(0.1f, 0.1f);
        p.HasBend = true;
        p.Flags |= PoseFlags.Head | PoseFlags.Fingers;
        Assert.Equal(PoseCodec.MaxEncodedSize, Encode(p).Len);
    }

    [Fact]
    public void ABufferTooSmallForTheGripEncodesNothing()
    {
        var p = Hands(aim: false, grip: 3);
        Assert.Equal(0, PoseCodec.Encode(p, new byte[PoseCodec.SizeFor(p.Flags) + 1]));
    }
}

/// <summary>Extension bits 1 and 2 side by side: the chosen grip's byte, then the pack hand's (#257).</summary>
public class PoseGripAndPackTests
{
    static PosePacket Hands(bool aim, sbyte grip, byte pack) =>
        new()
        {
            Flags = PoseFlags.LeftHand | PoseFlags.RightHand | PoseFlags.VrActive,
            Sequence = 12,
            LeftHandPosition = new Vector3(0.1f, 0.2f, 0.3f),
            LeftHandRotation = Quaternion.Identity,
            RightHandPosition = new Vector3(-0.1f, 0.2f, 0.3f),
            RightHandRotation = Quaternion.Identity,
            HasAim = aim,
            LeftAimInGrip = aim ? UnityQuat.Euler(52f, 3f, -1f) : Quaternion.Identity,
            RightAimInGrip = aim ? UnityQuat.Euler(41f, -2f, 4f) : Quaternion.Identity,
            GripChoice = grip,
            PackHand = pack,
        };

    static int Parts => PoseCodec.SizeFor(Hands(false, 0, 0).Flags);

    static byte[] Encoded(in PosePacket p)
    {
        var buf = new byte[PoseCodec.MaxEncodedSize];
        int len = PoseCodec.Encode(p, buf);
        Assert.NotEqual(0, len);
        Array.Resize(ref buf, len);
        return buf;
    }

    /// <summary>The aim read of every released build: bit 0 and the whole aim present. It knows neither bit 1 nor
    /// bit 2 and never reads past the aim.</summary>
    static bool ReleasedHasAim(byte[] d) =>
        d.Length >= Parts + PoseCodec.AimSize && (d[Parts] & 1) != 0;

    [Theory]
    [InlineData(false, 5, 1)]
    [InlineData(false, -128, 2)]
    [InlineData(true, -23, 1)]
    [InlineData(true, 127, 2)]
    public void GripAndPack_RoundTrip_TheGripByteFirst(bool aim, sbyte grip, byte pack)
    {
        var p = Hands(aim, grip, pack);
        var d = Encoded(p);
        int g = Parts + (aim ? PoseCodec.AimSize : 1);
        Assert.Equal(g + PoseCodec.GripSize + PoseCodec.PackSize, d.Length);
        Assert.Equal((aim ? 1 : 0) | 2 | PoseCodec.PackBit, d[Parts]);
        Assert.Equal((byte)grip, d[g]);
        Assert.Equal(pack, d[g + 1]);

        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.Equal(aim, r.HasAim);
        Assert.Equal(grip, r.GripChoice);
        Assert.Equal(pack, r.PackHand);
        if (aim)
            TestUtil.SameRotation(p.RightAimInGrip, r.RightAimInGrip, 0.5f);
        Assert.Equal(p.RightHandPosition, r.RightHandPosition);
    }

    [Fact]
    public void AReleasedDecoder_SkipsBothBytes()
    {
        var both = Encoded(Hands(true, -4, 2));
        var aimOnly = Encoded(Hands(true, 0, 0));
        Assert.True(both.Length <= PoseCodec.MaxPacketSize);
        Assert.True(ReleasedHasAim(both));
        Assert.Equal(aimOnly.AsSpan(Parts + 1, 8).ToArray(), both.AsSpan(Parts + 1, 8).ToArray());
        Assert.Equal(aimOnly.AsSpan(0, Parts).ToArray(), both.AsSpan(0, Parts).ToArray());

        // Three extension bytes: too short for the aim, so no aim is read from the grip and pack bytes.
        Assert.False(ReleasedHasAim(Encoded(Hands(false, -4, 2))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOldFrameWithBit1AndNoBit2_DecodesTheGripAndNoPack(bool aim)
    {
        // What a build with the grip choice and no pack hand sends: the flags byte, any aim, then the grip byte.
        var withPackField = Encoded(Hands(aim, 0, 0));
        var old = new byte[withPackField.Length + (aim ? 1 : 2)];
        withPackField.CopyTo(old, 0);
        old[Parts] = (byte)((aim ? 1 : 0) | 2);
        old[^1] = unchecked((byte)-7);

        Assert.True(PoseCodec.Decode(old, old.Length, out var r));
        Assert.Equal(aim, r.HasAim);
        Assert.Equal(-7, r.GripChoice);
        Assert.Equal(0, r.PackHand);
        // And this build sends those same bytes while no pack is carried.
        Assert.Equal(old, Encoded(Hands(aim, -7, 0)));
    }

    [Fact]
    public void ACutShortGripByte_DropsThePackToo()
    {
        var d = Encoded(Hands(false, 9, 2));
        Assert.True(PoseCodec.Decode(d, d.Length - 2, out var r));
        Assert.Equal(0, r.GripChoice);
        Assert.Equal(0, r.PackHand);
        Assert.True(PoseCodec.Decode(d, d.Length - 1, out r));
        Assert.Equal(9, r.GripChoice);
        Assert.Equal(0, r.PackHand);
    }
}

/// <summary>Extension bits 3 and 4, the eye gaze (#303), against released decoders and the bits before them.</summary>
public class PoseGazeTests
{
    static readonly float Rim = MathF.Sin(EyeGaze.MaxDegrees * UnityQuat.Deg2Rad);

    static PosePacket Hands(bool aim, sbyte grip, byte pack, Vector2? gaze) =>
        new()
        {
            Flags = PoseFlags.LeftHand | PoseFlags.RightHand | PoseFlags.VrActive,
            Sequence = 12,
            LeftHandPosition = new Vector3(0.1f, 0.2f, 0.3f),
            LeftHandRotation = Quaternion.Identity,
            RightHandPosition = new Vector3(-0.1f, 0.2f, 0.3f),
            RightHandRotation = Quaternion.Identity,
            HasAim = aim,
            LeftAimInGrip = aim ? UnityQuat.Euler(52f, 3f, -1f) : Quaternion.Identity,
            RightAimInGrip = aim ? UnityQuat.Euler(41f, -2f, 4f) : Quaternion.Identity,
            GripChoice = grip,
            PackHand = pack,
            HasGaze = gaze.HasValue,
            Gaze = gaze ?? Vector2.Zero,
        };

    static int Parts => PoseCodec.SizeFor(Hands(false, 0, 0, null).Flags);

    static byte[] Encoded(in PosePacket p)
    {
        var buf = new byte[PoseCodec.MaxEncodedSize];
        int len = PoseCodec.Encode(p, buf);
        Assert.NotEqual(0, len);
        Array.Resize(ref buf, len);
        return buf;
    }

    /// <summary>A packet with the hand parts, then <paramref name="ext"/> bytes as the extension.</summary>
    static byte[] WithExtension(params byte[] ext)
    {
        var parts = Encoded(Hands(false, 0, 0, null));
        var d = new byte[parts.Length + ext.Length];
        parts.CopyTo(d, 0);
        ext.CopyTo(d, parts.Length);
        return d;
    }

    /// <summary>The aim read of every released build: bit 0 and the whole aim present.</summary>
    static bool ReleasedHasAim(byte[] d) =>
        d.Length >= Parts + PoseCodec.AimSize && (d[Parts] & 1) != 0;

    /// <summary>A build that knows bits 0 to 2 only: it reads the grip and pack bytes in bit order and stops.</summary>
    static (sbyte Grip, byte Pack) Bits0To2(byte[] d)
    {
        int ext = d[Parts];
        int q = Parts + 1 + ((ext & 1) != 0 ? 8 : 0);
        sbyte grip = (ext & 2) != 0 ? (sbyte)d[q++] : (sbyte)0;
        byte pack = (ext & 4) != 0 ? d[q] : (byte)0;
        return (grip, pack);
    }

    [Fact]
    public void WithoutGaze_TheBytesAreUnchanged()
    {
        Assert.Equal(
            Parts + PoseCodec.AimSize + PoseCodec.GripSize + PoseCodec.PackSize,
            Encoded(Hands(true, 3, 1, null)).Length
        );
        Assert.Equal(Parts, Encoded(Hands(false, 0, 0, null)).Length);
    }

    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(false, -5, 0)]
    [InlineData(false, 0, 2)]
    [InlineData(true, 7, 1)]
    public void Gaze_RoundTripsBesideAnyExtension(bool aim, sbyte grip, byte pack)
    {
        var gaze = new Vector2(0.31f, -0.27f);
        var p = Hands(aim, grip, pack, gaze);
        var d = Encoded(p);
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.True(r.HasGaze);
        TestUtil.Near(gaze.X, r.Gaze.X, 1f / 127f);
        TestUtil.Near(gaze.Y, r.Gaze.Y, 1f / 127f);
        Assert.Equal(aim, r.HasAim);
        Assert.Equal(grip, r.GripChoice);
        Assert.Equal(pack, r.PackHand);
        if (aim)
            TestUtil.SameRotation(p.RightAimInGrip, r.RightAimInGrip, 0.5f);
    }

    [Fact]
    public void Gaze_AddsThreeBytesAlone_AndTwoBesideAnotherExtension()
    {
        var g = new Vector2(0.1f, 0.2f);
        Assert.Equal(Parts + 3, Encoded(Hands(false, 0, 0, g)).Length);
        Assert.Equal(
            Encoded(Hands(true, 4, 2, null)).Length + PoseCodec.GazeSize,
            Encoded(Hands(true, 4, 2, g)).Length
        );
    }

    [Fact]
    public void TheFlagsByte_HasBits3And4()
    {
        var d = Encoded(Hands(false, 0, 0, new Vector2(0.1f, 0.2f)));
        Assert.Equal(PoseCodec.GazeXBit | PoseCodec.GazeYBit, d[Parts]);
        Assert.Equal(8 | 16, PoseCodec.GazeXBit | PoseCodec.GazeYBit);
    }

    [Fact]
    public void AReleasedDecoder_ReadsTheSameAimBesideGaze_AndNoAimFromGazeAlone()
    {
        var withGaze = Encoded(Hands(true, 0, 0, new Vector2(-0.2f, 0.3f)));
        var aimOnly = Encoded(Hands(true, 0, 0, null));
        Assert.True(withGaze.Length <= PoseCodec.MaxPacketSize);
        Assert.True(ReleasedHasAim(withGaze));
        Assert.Equal(
            aimOnly.AsSpan(Parts + 1, 8).ToArray(),
            withGaze.AsSpan(Parts + 1, 8).ToArray()
        );

        var gazeOnly = Encoded(Hands(false, 0, 0, new Vector2(-0.2f, 0.3f)));
        Assert.True(gazeOnly.Length - Parts < PoseCodec.AimSize);
        Assert.False(ReleasedHasAim(gazeOnly));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABits0To2Decoder_FindsGripAndPackAtTheirOldOffsets(bool aim)
    {
        var d = Encoded(Hands(aim, -9, 2, new Vector2(0.4f, 0.1f)));
        Assert.Equal(((sbyte)-9, (byte)2), Bits0To2(d));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(200)]
    public void ThePackByteIsSkipped_EvenWhenItsValueIsInvalid(byte pack)
    {
        // bits 2, 3, 4: the pack byte, then gaze x = 0.25, y = -0.125 (as signed bytes of 127ths).
        var d = WithExtension(4 | 8 | 16, pack, 32, unchecked((byte)-16));
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.Equal(0, r.PackHand);
        Assert.True(r.HasGaze);
        TestUtil.Near(32f / 127f, r.Gaze.X, 1e-5f);
        TestUtil.Near(-16f / 127f, r.Gaze.Y, 1e-5f);
    }

    [Fact]
    public void OnlyBit3_GivesNoGaze()
    {
        var d = WithExtension(8, 20);
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.False(r.HasGaze);
        Assert.Equal(Vector2.Zero, r.Gaze);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GazeBytesCutShort_GiveNoGazeAndNoThrow(bool aim)
    {
        var d = Encoded(Hands(aim, 3, 1, new Vector2(0.2f, 0.2f)));
        for (int cut = 1; cut <= 2; cut++)
        {
            Assert.True(PoseCodec.Decode(d, d.Length - cut, out var r));
            Assert.False(r.HasGaze);
            Assert.Equal(1, r.PackHand);
        }
    }

    [Fact]
    public void Byte0x80_DecodesLike0x81_OnTheLeftRim()
    {
        Assert.True(PoseCodec.Decode(WithExtension(8 | 16, 0x80, 0), Parts + 3, out var a));
        Assert.True(PoseCodec.Decode(WithExtension(8 | 16, 0x81, 0), Parts + 3, out var b));
        Assert.Equal(b.Gaze, a.Gaze);
        TestUtil.Near(-Rim, a.Gaze.X, 1e-5f);
        Assert.Equal(0f, a.Gaze.Y);
    }

    [Theory]
    [InlineData(0x7F, 0x7F)]
    [InlineData(0x80, 0x7F)]
    [InlineData(0x60, 0x90)]
    public void HostileBytes_AreClampedToTheCone(byte x, byte y)
    {
        var d = WithExtension(8 | 16, x, y);
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.True(r.HasGaze);
        Assert.True(r.Gaze.Length() <= Rim + 1e-5f, $"got {r.Gaze}");
    }

    [Fact]
    public void ANaNGaze_GoesOutAsStraightAhead()
    {
        var d = Encoded(Hands(false, 0, 0, new Vector2(float.NaN, 0.2f)));
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.True(r.HasGaze);
        Assert.Equal(Vector2.Zero, r.Gaze);
    }
}

/// <summary>Extension bits 5 and 6, the sender's own bend (#346), against the decoders of older builds.</summary>
public class PoseBendTests
{
    static PosePacket Hands(bool aim, sbyte grip, byte pack, Vector2? gaze, Vector2? bend) =>
        new()
        {
            Flags = PoseFlags.LeftHand | PoseFlags.RightHand | PoseFlags.VrActive,
            Sequence = 12,
            LeftHandRotation = Quaternion.Identity,
            RightHandRotation = Quaternion.Identity,
            HasAim = aim,
            LeftAimInGrip = Quaternion.Identity,
            RightAimInGrip = Quaternion.Identity,
            GripChoice = grip,
            PackHand = pack,
            HasGaze = gaze.HasValue,
            Gaze = gaze ?? Vector2.Zero,
            HasBend = bend.HasValue,
            Bend = bend ?? Vector2.Zero,
        };

    static int Parts => PoseCodec.SizeFor(Hands(false, 0, 0, null, null).Flags);

    static byte[] Encoded(in PosePacket p)
    {
        var buf = new byte[PoseCodec.MaxEncodedSize];
        int len = PoseCodec.Encode(p, buf);
        Assert.NotEqual(0, len);
        Array.Resize(ref buf, len);
        return buf;
    }

    [Theory]
    [InlineData(false, 0, 0, false)]
    [InlineData(true, 0, 0, true)]
    [InlineData(false, -5, 2, true)]
    [InlineData(true, 7, 1, false)]
    public void Bend_RoundTripsBesideAnyExtension(bool aim, sbyte grip, byte pack, bool gaze)
    {
        Vector2? look = gaze ? new Vector2(0.2f, -0.1f) : null;
        var d = Encoded(Hands(aim, grip, pack, look, new Vector2(-3.4f, 11.8f)));
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.True(r.HasBend);
        TestUtil.Near(-3.4f, r.Bend.X, PoseCodec.BendUnit / 2f + 1e-3f);
        TestUtil.Near(11.8f, r.Bend.Y, PoseCodec.BendUnit / 2f + 1e-3f);
        Assert.Equal(aim, r.HasAim);
        Assert.Equal(grip, r.GripChoice);
        Assert.Equal(pack, r.PackHand);
        Assert.Equal(gaze, r.HasGaze);
    }

    [Fact]
    public void AnUprightPlayerSaysSo_AndAnOlderBuildSaysNothing()
    {
        var upright = Encoded(Hands(false, 0, 0, null, Vector2.Zero));
        Assert.True(PoseCodec.Decode(upright, upright.Length, out var r));
        Assert.True(r.HasBend);
        Assert.Equal(Vector2.Zero, r.Bend);

        var older = Encoded(Hands(true, 3, 1, new Vector2(0.1f, 0f), null));
        Assert.True(PoseCodec.Decode(older, older.Length, out r));
        Assert.False(r.HasBend);
    }

    [Fact]
    public void OlderDecoders_FindEverythingWhereItWas()
    {
        var gaze = new Vector2(0.2f, 0.1f);
        var without = Encoded(Hands(true, -9, 2, gaze, null));
        var with = Encoded(Hands(true, -9, 2, gaze, new Vector2(12f, 4f)));
        Assert.Equal(without.Length + PoseCodec.BendSize, with.Length);
        Assert.Equal(without.AsSpan(0, Parts).ToArray(), with.AsSpan(0, Parts).ToArray());
        Assert.Equal(
            without.AsSpan(Parts + 1).ToArray(),
            with.AsSpan(Parts + 1, without.Length - Parts - 1).ToArray()
        );
        // A released decoder reads an aim from bit 0 and nine trailing bytes: everything else together stays under.
        Assert.True(
            Encoded(Hands(false, -9, 2, gaze, new Vector2(12f, 4f))).Length - Parts
                < PoseCodec.AimSize
        );
        Assert.True(PoseCodec.MaxEncodedSize <= PoseCodec.MaxPacketSize);
    }

    [Fact]
    public void BendBytesCutShort_GiveNoBend_AndKeepTheGaze()
    {
        var d = Encoded(Hands(true, 3, 1, new Vector2(0.2f, 0.2f), new Vector2(5f, 5f)));
        for (int cut = 1; cut <= 2; cut++)
        {
            Assert.True(PoseCodec.Decode(d, d.Length - cut, out var r));
            Assert.False(r.HasBend);
            Assert.True(r.HasGaze);
        }
    }

    [Theory]
    [InlineData(0x7F, 0x7F)]
    [InlineData(0x80, 0x80)]
    public void HostileBytes_BendNoFurtherThanABodyCan(byte x, byte y)
    {
        var d = Encoded(Hands(false, 0, 0, null, Vector2.Zero));
        d[Parts + 1] = x;
        d[Parts + 2] = y;
        Assert.True(PoseCodec.Decode(d, d.Length, out var r));
        Assert.True(r.Bend.Length() <= BodyLean.MaxForwardDeg + 1e-3f, $"got {r.Bend}");
    }

    [Fact]
    public void Lerp_BlendsTheBend_AndDiffersSeesIt()
    {
        var a = Hands(false, 0, 0, null, Vector2.Zero);
        var b = Hands(false, 0, 0, null, new Vector2(12f, 0f));
        TestUtil.Near(3f, PoseBlend.Lerp(a, b, 0.25f).Bend.X, 1e-4f);
        Assert.True(PoseBlend.Differs(a, b, 0.005f, 1f, 0.02f));
        Assert.False(
            PoseBlend.Differs(a, Hands(false, 0, 0, null, new Vector2(0.5f, 0f)), 0.005f, 1f, 0.02f)
        );
        Assert.True(PoseBlend.Differs(a, Hands(false, 0, 0, null, null), 0.005f, 1f, 0.02f));
    }
}
