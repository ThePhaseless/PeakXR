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
