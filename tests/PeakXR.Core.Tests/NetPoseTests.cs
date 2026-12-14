using System.Linq;

namespace PeakXR.Core.Tests;

public class PoseFrameTests
{
    static PosePacket WorldPose() =>
        new()
        {
            Flags = PoseFlags.Head | PoseFlags.LeftHand | PoseFlags.RightHand,
            HeadPosition = new Vector3(10.1f, 5.6f, -3f),
            HeadRotation = UnityQuat.Euler(10f, 80f, 5f),
            LeftHandPosition = new Vector3(9.8f, 5.1f, -2.7f),
            LeftHandRotation = UnityQuat.Euler(-30f, 45f, 0f),
            RightHandPosition = new Vector3(10.4f, 5.0f, -2.5f),
            RightHandRotation = UnityQuat.Euler(0f, 120f, 90f),
        };

    [Fact]
    public void ToLocal_ThenToWorld_RoundTrips()
    {
        var root = new Vector3(10f, 5f, -3f);
        var world = WorldPose();
        var local = PoseFrame.ToLocal(world, root, 73f, 73f);
        var back = PoseFrame.ToWorld(local, root, 73f);
        TestUtil.Near(world.HeadPosition, back.HeadPosition);
        TestUtil.Near(world.LeftHandPosition, back.LeftHandPosition);
        TestUtil.Near(world.RightHandPosition, back.RightHandPosition);
        TestUtil.SameRotation(world.HeadRotation, back.HeadRotation);
        TestUtil.SameRotation(world.RightHandRotation, back.RightHandRotation);
    }

    [Fact]
    public void ABodyOffTheLook_SendsTheHeadOverTheBody_SoACopyFacingTheLookBendsNothing()
    {
        // The owner's body stands 70 degrees off a glance; a peer's copy always faces the look (CharacterSyncer.cs:33-55
        // sends lookValues and hipLocation, never a rotation). The head 0.24 m ahead of the owner's body has to land
        // 0.24 m ahead of the copy, or the copy's lean wants 2 * 0.24 * sin(35) = 0.27 m.
        var root = new Vector3(10f, 5f, -3f);
        const float body = 20f;
        const float look = 90f;
        var ahead = new Vector3(0f, 1.1f, 0.24f);
        var world = WorldPose();
        world.HeadPosition = root + UnityQuat.Rotate(UnityQuat.Euler(0f, body, 0f), ahead);
        var copy = PoseFrame.ToWorld(PoseFrame.ToLocal(world, root, look, body), root, look);
        TestUtil.Near(
            root + UnityQuat.Rotate(UnityQuat.Euler(0f, look, 0f), ahead),
            copy.HeadPosition
        );
    }

    [Fact]
    public void ABodyOffTheLook_KeepsTheHeadsRotationAndTheHandsWhereTheyAre()
    {
        // The head look on the copy and the hands' reach stay in the world, on the look's frame.
        var root = new Vector3(10f, 5f, -3f);
        var world = WorldPose();
        var copy = PoseFrame.ToWorld(PoseFrame.ToLocal(world, root, 90f, 20f), root, 90f);
        TestUtil.SameRotation(world.HeadRotation, copy.HeadRotation);
        TestUtil.Near(world.LeftHandPosition, copy.LeftHandPosition);
        TestUtil.Near(world.RightHandPosition, copy.RightHandPosition);
        TestUtil.SameRotation(world.RightHandRotation, copy.RightHandRotation);
    }

    [Fact]
    public void ToWorld_TheHeadInTheCopysFacing_StaysOnItsEyesThroughAGlance()
    {
        // A glances 70 degrees at 200 deg/s on a still body (heading 0): the neck keeps D0, so the sent head is the body's
        // unbent eyes. B plays the pose PoseRate.Delay late at the yaw of that moment, while its copy faces the synced
        // look now, 78 ms behind A's. Rebuilt in that facing the head stays on the copy's eyes; at the playback yaw it sat
        // up to 20 degrees round them, a bend the copy's lean would chase.
        const double delay = 0.1;
        const double trail = 0.078;
        var root = new Vector3(4f, 2f, -1f);
        var eyes = new Vector3(0f, 0.62f, 0.14f);
        static float Look(double t) => (float)Math.Clamp(t * 200.0, 0.0, 70.0);
        float worst = 0f,
            worstAtPlayback = 0f;
        for (int frame = 0; frame <= 90; frame++)
        {
            double t = frame / 90.0;
            double built = t - delay;
            var world = new PosePacket
            {
                Flags = PoseFlags.Head,
                HeadPosition = root + eyes,
                HeadRotation = UnityQuat.Euler(0f, Look(built), 0f),
            };
            var local = PoseFrame.ToLocal(world, root, Look(built), 0f);
            float facing = Look(t - trail);
            float playback = Look(built - trail);
            var copyEyes = root + UnityQuat.Rotate(UnityQuat.Euler(0f, facing, 0f), eyes);
            worst = Math.Max(
                worst,
                Vector3.Distance(
                    copyEyes,
                    PoseFrame.ToWorld(local, root, playback, facing).HeadPosition
                )
            );
            worstAtPlayback = Math.Max(
                worstAtPlayback,
                Vector3.Distance(copyEyes, PoseFrame.ToWorld(local, root, playback).HeadPosition)
            );
        }
        Assert.True(worst <= 0.01f, $"head off the copy's eyes by {worst} m");
        Assert.True(worstAtPlayback > 0.03f, $"at the playback yaw only {worstAtPlayback} m");
    }

    [Fact]
    public void ToLocal_FramedWithTheBuiltLookAndHeading_ASnapBeforeTheSendTurnsNothing()
    {
        // A builds its pose at look 10 with the body on it, and a 30 degree snap lands before NetPoseSync sends it one
        // Update later. Framed with the look and heading it was built on, the copy rebuilt at the playback yaw (the
        // built look) shows the pose where A had it; framed with the look at send time it turned 30 degrees.
        var root = new Vector3(10f, 5f, -3f);
        var world = WorldPose();
        var copy = PoseFrame.ToWorld(PoseFrame.ToLocal(world, root, 10f, 10f), root, 10f, 10f);
        TestUtil.Near(world.HeadPosition, copy.HeadPosition);
        TestUtil.Near(world.LeftHandPosition, copy.LeftHandPosition);
        TestUtil.Near(world.RightHandPosition, copy.RightHandPosition);
        TestUtil.SameRotation(world.HeadRotation, copy.HeadRotation);
        TestUtil.SameRotation(world.RightHandRotation, copy.RightHandRotation);
        var atSend = PoseFrame.ToWorld(PoseFrame.ToLocal(world, root, 40f, 40f), root, 10f, 10f);
        Assert.True(Vector3.Distance(world.RightHandPosition, atSend.RightHandPosition) > 0.1f);
    }

    [Fact]
    public void ToLocal_UsesYawSoForwardHandIsPositiveZ()
    {
        // Character faces +X (yaw 90). A hand half a metre in front of the hip is local +Z.
        var root = new Vector3(1f, 2f, 3f);
        var world = new PosePacket
        {
            Flags = PoseFlags.RightHand,
            RightHandPosition = root + new Vector3(0.5f, 0f, 0f),
            RightHandRotation = UnityQuat.Euler(0f, 90f, 0f),
        };
        var local = PoseFrame.ToLocal(world, root, 90f, 90f);
        TestUtil.Near(new Vector3(0f, 0f, 0.5f), local.RightHandPosition);
        TestUtil.SameRotation(Quaternion.Identity, local.RightHandRotation);
    }

    [Fact]
    public void ToWorld_FollowsTheReceiversRoot()
    {
        // The same local pose lands relative to wherever the receiver currently sees the character.
        var local = new PosePacket
        {
            Flags = PoseFlags.LeftHand,
            LeftHandPosition = new Vector3(-0.2f, 0.3f, 0.4f),
            LeftHandRotation = Quaternion.Identity,
        };
        var world = PoseFrame.ToWorld(local, new Vector3(100f, 0f, 0f), 180f);
        TestUtil.Near(new Vector3(100.2f, 0.3f, -0.4f), world.LeftHandPosition);
    }

    [Fact]
    public void KeepsFlagsSequenceAndFingers()
    {
        var p = WorldPose();
        p.Flags |= PoseFlags.Fingers | PoseFlags.Reserved4;
        p.Sequence = 77;
        p.LeftFingers = new FingerCurls(0.1f, 0.2f, 0.3f, 0.4f, 0.5f);
        var local = PoseFrame.ToLocal(p, Vector3.Zero, 30f, 30f);
        Assert.Equal(p.Flags, local.Flags);
        Assert.Equal(77, local.Sequence);
        Assert.Equal(0.3f, local.LeftFingers.Middle);
    }
}

public class PoseBlendTests
{
    [Fact]
    public void Lerp_InterpolatesPositionsRotationsAndFingers()
    {
        var a = new PosePacket
        {
            Flags = PoseFlags.Head | PoseFlags.Fingers,
            HeadPosition = Vector3.Zero,
            HeadRotation = Quaternion.Identity,
            LeftFingers = new FingerCurls(0, 0, 0, 0, 0),
        };
        var b = new PosePacket
        {
            Flags = PoseFlags.Head | PoseFlags.Fingers,
            HeadPosition = new Vector3(0, 0, 1),
            HeadRotation = UnityQuat.Euler(0, 90, 0),
            LeftFingers = new FingerCurls(1, 1, 1, 1, 1),
        };
        var m = PoseBlend.Lerp(a, b, 0.5f);
        TestUtil.Near(new Vector3(0, 0, 0.5f), m.HeadPosition);
        TestUtil.SameRotation(UnityQuat.Euler(0, 45, 0), m.HeadRotation, 0.01f);
        TestUtil.Near(0.5f, m.LeftFingers.Index);
    }

    [Fact]
    public void Lerp_PartPresentOnlyOnOneSide_UsesThatSide()
    {
        var a = new PosePacket
        {
            Flags = PoseFlags.Head,
            HeadRotation = Quaternion.Identity,
            RightHandRotation = Quaternion.Identity,
        };
        var b = new PosePacket
        {
            Flags = PoseFlags.Head | PoseFlags.RightHand,
            HeadRotation = Quaternion.Identity,
            RightHandPosition = new Vector3(1, 1, 1),
            RightHandRotation = Quaternion.Identity,
        };
        var early = PoseBlend.Lerp(a, b, 0.2f);
        Assert.False(early.HasRightHand);
        var late = PoseBlend.Lerp(a, b, 0.8f);
        Assert.True(late.HasRightHand);
        TestUtil.Near(new Vector3(1, 1, 1), late.RightHandPosition);
    }

    [Fact]
    public void Differs_IgnoresTinyChanges()
    {
        var a = new PosePacket
        {
            Flags = PoseFlags.RightHand,
            RightHandPosition = new Vector3(0, 1, 0),
            RightHandRotation = Quaternion.Identity,
        };
        var b = a;
        b.RightHandPosition += new Vector3(0.001f, 0, 0);
        b.RightHandRotation = UnityQuat.Euler(0.2f, 0, 0);
        Assert.False(PoseBlend.Differs(a, b, 0.005f, 1f, 0.02f));
    }

    [Fact]
    public void Differs_DetectsMoveTurnFingersAndFlags()
    {
        var a = new PosePacket
        {
            Flags = PoseFlags.RightHand | PoseFlags.Fingers,
            RightHandPosition = new Vector3(0, 1, 0),
            RightHandRotation = Quaternion.Identity,
        };
        var moved = a;
        moved.RightHandPosition += new Vector3(0.01f, 0, 0);
        var turned = a;
        turned.RightHandRotation = UnityQuat.Euler(0, 3, 0);
        var curled = a;
        curled.RightFingers.Index = 0.1f;
        var flags = a;
        flags.Flags |= PoseFlags.Head;
        Assert.True(PoseBlend.Differs(a, moved, 0.005f, 1f, 0.02f));
        Assert.True(PoseBlend.Differs(a, turned, 0.005f, 1f, 0.02f));
        Assert.True(PoseBlend.Differs(a, curled, 0.005f, 1f, 0.02f));
        Assert.True(PoseBlend.Differs(a, flags, 0.005f, 1f, 0.02f));
    }
}

public class PoseBufferTests
{
    static PosePacket At(ushort seq, float z) =>
        new()
        {
            Flags = PoseFlags.Head,
            Sequence = seq,
            HeadPosition = new Vector3(0, 0, z),
            HeadRotation = Quaternion.Identity,
        };

    [Fact]
    public void Sample_EmptyBuffer_ReturnsFalse()
    {
        Assert.False(new PoseBuffer().Sample(1.0, out _));
    }

    [Fact]
    public void Sample_InterpolatesBehindByDelay()
    {
        var buf = new PoseBuffer { Delay = 0.1 };
        buf.Push(At(1, 0f), 1.00);
        buf.Push(At(2, 1f), 1.04);
        buf.Push(At(3, 2f), 1.08);
        Assert.True(buf.Sample(1.12, out var p)); // render time 1.02: halfway between seq 1 and 2
        TestUtil.Near(0.5f, p.HeadPosition.Z, 1e-3f);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(60)]
    public void AMoveAfterARest_ShowsNoLaterThanAnyOther(int keepalives)
    {
        // At rest only keepalives come, 0.25 s apart give or take the network's jitter. Learned as the packets' spacing, they
        // spread the first packets of the next move out 0.1 s apart (b66: a lean drawn 0.3 to 0.5 s late).
        var buf = new PoseBuffer { Delay = 0.1 };
        ushort seq = 0;
        double now = 1.0;
        for (int i = 0; i < 30; i++, now += 1 / 30.0)
            buf.Push(At(++seq, 0f), now);
        for (int i = 0; i < keepalives; i++)
        {
            now += i % 2 == 0 ? 0.235 : 0.265;
            buf.Push(At(++seq, 0f), now);
        }
        double began = now;
        double latest = 0;
        for (int i = 1; i <= 45; i++)
        {
            now = began + i / 30.0;
            buf.Push(At(++seq, (float)(now - began)), now);
            Assert.True(buf.Sample(now, out var shown));
            latest = Math.Max(latest, now - began - shown.HeadPosition.Z);
        }
        Assert.InRange(latest, 0.09, 0.14);
    }

    [Fact]
    public void ABurstAfterARest_PlaysOutWithinATenthOfASecond()
    {
        // Four packets the network held up arrive in one frame, after a rest: still each on its own, and soon over.
        var buf = new PoseBuffer { Delay = 0.1 };
        ushort seq = 0;
        double now = 1.0;
        for (int i = 0; i < 60; i++, now += 0.245)
            buf.Push(At(++seq, 0f), now);
        for (int i = 1; i <= 4; i++)
            buf.Push(At(++seq, i), now);
        Assert.True(buf.Sample(now + 0.1 + 0.02, out var early));
        Assert.True(buf.Sample(now + 0.1 + 0.1, out var late));
        Assert.InRange(early.HeadPosition.Z, 1f, 3f);
        TestUtil.Near(4f, late.HeadPosition.Z, 1e-3f);
    }

    [Fact]
    public void Sample_PastNewest_HoldsNewest()
    {
        var buf = new PoseBuffer { Delay = 0.1 };
        buf.Push(At(1, 0f), 1.00);
        buf.Push(At(2, 1f), 1.04);
        Assert.True(buf.Sample(5.0, out var p));
        TestUtil.Near(1f, p.HeadPosition.Z);
    }

    [Fact]
    public void Sample_BeforeOldest_HoldsOldest()
    {
        var buf = new PoseBuffer { Delay = 0.1 };
        buf.Push(At(1, 3f), 1.00);
        Assert.True(buf.Sample(1.0, out var p));
        TestUtil.Near(3f, p.HeadPosition.Z);
    }

    [Fact]
    public void Push_DropsOutOfOrderAndDuplicates()
    {
        var buf = new PoseBuffer();
        Assert.True(buf.Push(At(10, 0f), 1.00));
        Assert.False(buf.Push(At(9, 5f), 1.01));
        Assert.False(buf.Push(At(10, 5f), 1.02));
        Assert.True(buf.Push(At(11, 1f), 1.03));
        Assert.True(buf.Sample(10.0, out var p));
        TestUtil.Near(1f, p.HeadPosition.Z);
    }

    [Fact]
    public void Push_AcceptsSequenceWraparound()
    {
        var buf = new PoseBuffer();
        Assert.True(buf.Push(At(65535, 0f), 1.00));
        Assert.True(buf.Push(At(0, 1f), 1.04));
    }

    [Fact]
    public void Push_AfterLongSilence_AcceptsAnySequence()
    {
        // A peer that rejoins restarts its sequence; do not drop it for half the sequence range.
        var buf = new PoseBuffer();
        buf.Push(At(40000, 0f), 1.0);
        Assert.True(buf.Push(At(3, 7f), 1.0 + PoseBuffer.ResetAfter + 0.01));
        Assert.True(buf.Sample(100.0, out var p));
        TestUtil.Near(7f, p.HeadPosition.Z);
    }

    [Fact]
    public void Push_BunchedArrivals_AreSpreadSoInterpolationStaysSmooth()
    {
        // Two packets delivered in the same frame must not both get the same timestamp.
        var buf = new PoseBuffer { Delay = 0.1 };
        buf.Push(At(1, 0f), 1.00);
        buf.Push(At(2, 1f), 1.04);
        buf.Push(At(3, 2f), 1.12);
        buf.Push(At(4, 3f), 1.12);
        Assert.True(buf.Sample(1.22, out var a));
        Assert.True(buf.Sample(1.24, out var b));
        Assert.True(b.HeadPosition.Z > a.HeadPosition.Z);
    }

    [Fact]
    public void Push_AfterIdleGap_HoldsOldPoseUntilJustBeforeNewOne()
    {
        // A sender that stood still sends keepalives only; when it moves again the pose should not
        // crawl across the whole idle gap.
        var buf = new PoseBuffer { Delay = 0.1 };
        for (int i = 0; i < 5; i++)
            buf.Push(At((ushort)(i + 1), 0f), 1.00 + i * 0.04);
        buf.Push(At(6, 1f), 1.40);
        Assert.True(buf.Sample(1.40, out var mid)); // render time 1.30, well inside the idle gap
        TestUtil.Near(0f, mid.HeadPosition.Z, 1e-3f);
    }

    [Fact]
    public void Clear_Empties()
    {
        var buf = new PoseBuffer();
        buf.Push(At(1, 0f), 1.0);
        buf.Clear();
        Assert.Equal(0, buf.Count);
        Assert.False(buf.Sample(2.0, out _));
    }

    [Fact]
    public void ManyPushes_KeepBoundedSize()
    {
        var buf = new PoseBuffer { Delay = 0.1 };
        for (int i = 0; i < 1000; i++)
        {
            buf.Push(At((ushort)i, i), i * 0.04);
            buf.Sample(i * 0.04, out _);
        }
        Assert.True(buf.Count <= PoseBuffer.Capacity);
    }
}

public class TokenBucketTests
{
    [Fact]
    public void AllowsBurstThenRefillRate()
    {
        var bucket = new TokenBucket(3f, 10f);
        Assert.True(bucket.TryTake(0.0));
        Assert.True(bucket.TryTake(0.0));
        Assert.True(bucket.TryTake(0.0));
        Assert.False(bucket.TryTake(0.0));
        Assert.False(bucket.TryTake(0.05));
        Assert.True(bucket.TryTake(0.1));
        Assert.False(bucket.TryTake(0.1));
    }

    [Fact]
    public void RefillCapsAtCapacity()
    {
        var bucket = new TokenBucket(2f, 10f);
        bucket.TryTake(0.0);
        int taken = 0;
        for (int i = 0; i < 10; i++)
            if (bucket.TryTake(100.0))
                taken++;
        Assert.Equal(2, taken);
    }
}

public class PoseSendGateTests
{
    static PosePacket Hand(float x) =>
        new()
        {
            Flags = PoseFlags.RightHand,
            RightHandPosition = new Vector3(x, 0, 0),
            RightHandRotation = Quaternion.Identity,
        };

    [Fact]
    public void FirstPose_Sends()
    {
        var gate = new PoseSendGate { Rate = 20f };
        Assert.True(gate.ShouldSend(0.0, Hand(0)));
    }

    [Fact]
    public void RespectsRate()
    {
        var gate = new PoseSendGate { Rate = 20f };
        gate.MarkSent(0.0, Hand(0));
        Assert.False(gate.ShouldSend(0.02, Hand(1)));
        Assert.True(gate.ShouldSend(0.05, Hand(1)));
    }

    [Fact]
    public void AverageRateMatchesSettingAt90Fps()
    {
        var gate = new PoseSendGate { Rate = 25f };
        int sent = 0;
        for (int frame = 0; frame < 900; frame++)
        {
            double t = frame / 90.0;
            var p = Hand(frame);
            if (gate.ShouldSend(t, p))
            {
                gate.MarkSent(t, p);
                sent++;
            }
        }
        Assert.InRange(sent, 245, 255);
    }

    [Fact]
    public void UnchangedPose_SendsOnlyKeepAlive()
    {
        var gate = new PoseSendGate { Rate = 30f, KeepAlive = 0.25f };
        gate.MarkSent(0.0, Hand(0));
        Assert.False(gate.ShouldSend(0.1, Hand(0)));
        Assert.False(gate.ShouldSend(0.2, Hand(0)));
        Assert.True(gate.ShouldSend(0.26, Hand(0)));
    }

    [Fact]
    public void KeepAlive_IsShorterThanDriverStaleTime()
    {
        Assert.True(new PoseSendGate().KeepAlive < 0.5f);
    }

    [Fact]
    public void Reset_SendsImmediately()
    {
        var gate = new PoseSendGate { Rate = 20f };
        gate.MarkSent(0.0, Hand(0));
        gate.Reset();
        Assert.True(gate.ShouldSend(0.001, Hand(0)));
    }

    [Fact]
    public void Due_BeforeAnySend() => Assert.True(new PoseSendGate().Due(0.0));

    [Fact]
    public void Due_FollowsRate()
    {
        var gate = new PoseSendGate { Rate = 25f };
        gate.MarkSent(0.0, Hand(0));
        Assert.False(gate.Due(0.01));
        Assert.True(gate.Due(0.04));
    }

    [Fact]
    public void NotDue_NeverSends()
    {
        var gate = new PoseSendGate { Rate = 25f };
        for (int frame = 0; frame < 900; frame++)
        {
            double t = frame / 90.0;
            var p = Hand(frame);
            if (!gate.Due(t))
                Assert.False(gate.ShouldSend(t, p));
            else if (gate.ShouldSend(t, p))
                gate.MarkSent(t, p);
        }
    }

    [Theory]
    [InlineData(0.025001)]
    [InlineData(0.0278)]
    [InlineData(0.0333)]
    public void RideGate_SendsOnEveryPunTick(double gap)
    {
        // PUN ticks at SerializationRate 30 are never closer than 1000 / 30 - 8 ms apart (PhotonHandler restarts its
        // stopwatch after RunViewUpdate), so a gate at RideRate must never skip one.
        var gate = new PoseSendGate { Rate = PoseRate.RideRate };
        for (int tick = 0; tick < 200; tick++)
        {
            double t = tick * gap;
            var p = Hand(tick);
            Assert.True(gate.ShouldSend(t, p), $"tick {tick} at {t:F4} s skipped");
            gate.MarkSent(t, p);
        }
    }
}

public class HandshakeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EncodeParse_RoundTrips(bool vr)
    {
        object value = Handshake.Encode(vr);
        Assert.True(Handshake.TryParse(value, out int protocol, out bool parsedVr));
        Assert.Equal(Handshake.Protocol, protocol);
        Assert.Equal(vr, parsedVr);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1")]
    [InlineData(1.5f)]
    [InlineData(0)]
    [InlineData(-5)]
    public void TryParse_RejectsGarbage(object value)
    {
        Assert.False(Handshake.TryParse(value, out _, out _));
    }

    [Fact]
    public void ProtocolMatchesCodecVersion()
    {
        Assert.Equal(PoseCodec.Version, Handshake.Protocol);
    }

    [Fact]
    public void RideBit_RoundTrips()
    {
        Assert.True(
            Handshake.TryParse(Handshake.Encode(true, true), out _, out bool vr, out bool rides)
        );
        Assert.True(vr);
        Assert.True(rides);
        Assert.True(Handshake.TryParse(Handshake.Encode(false, true), out _, out vr, out rides));
        Assert.False(vr);
        Assert.True(rides);
        Assert.True(Handshake.TryParse(Handshake.Encode(true), out _, out vr, out rides));
        Assert.True(vr);
        Assert.False(rides);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RideBit_InvisibleToReleasedBuilds(bool vr)
    {
        // The parse every release from v0.1.0 to v0.3.2 runs, written out so a change to TryParse cannot hide a break.
        int raw = Handshake.Encode(vr, true);
        Assert.True(raw > 0);
        int protocol = raw & 0xFFFF;
        Assert.Equal(Handshake.Protocol, protocol);
        Assert.Equal(vr, (raw & (1 << 16)) != 0);
        Assert.True(Handshake.Compatible(protocol));
    }
}

public class PeerTableTests
{
    [Fact]
    public void TracksCompatiblePeersAsTargets()
    {
        var peers = new PeerTable();
        Assert.True(peers.Set(5, Handshake.Encode(true)));
        Assert.True(peers.Set(7, Handshake.Encode(false)));
        Assert.Equal(2, peers.Count);
        Assert.Equal(new[] { 5, 7 }, peers.Targets.OrderBy(x => x));
        Assert.True(peers.IsVr(5));
        Assert.False(peers.IsVr(7));
        Assert.True(peers.IsPeer(7));
    }

    [Fact]
    public void VanillaOrIncompatible_IsNotAPeer()
    {
        var peers = new PeerTable();
        Assert.False(peers.Set(3, null));
        Assert.False(peers.Set(4, Handshake.Protocol + 1));
        Assert.Equal(0, peers.Count);
        Assert.Empty(peers.Targets);
        Assert.False(peers.IsPeer(3));
    }

    [Fact]
    public void Set_SameValue_ReportsNoChange()
    {
        var peers = new PeerTable();
        peers.Set(5, Handshake.Encode(true));
        var targets = peers.Targets;
        Assert.False(peers.Set(5, Handshake.Encode(true)));
        Assert.Same(targets, peers.Targets);
        Assert.True(peers.Set(5, Handshake.Encode(false)));
    }

    [Fact]
    public void Set_PropertyCleared_RemovesPeer()
    {
        var peers = new PeerTable();
        peers.Set(5, Handshake.Encode(true));
        Assert.True(peers.Set(5, null));
        Assert.Equal(0, peers.Count);
    }

    [Fact]
    public void RemoveAndClear()
    {
        var peers = new PeerTable();
        peers.Set(5, Handshake.Encode(true));
        peers.Set(6, Handshake.Encode(true));
        Assert.True(peers.Remove(5));
        Assert.False(peers.Remove(5));
        Assert.Equal(new[] { 6 }, peers.Targets);
        peers.Clear();
        Assert.Empty(peers.Targets);
    }

    [Fact]
    public void AllRidePeers_NeedNoPoseEvent()
    {
        var peers = new PeerTable();
        Assert.True(peers.Set(5, Handshake.Encode(true, true)));
        Assert.True(peers.Set(7, Handshake.Encode(false, true)));
        Assert.Equal(2, peers.RideCount);
        Assert.True(peers.Rides(5));
        Assert.True(peers.Rides(7));
        Assert.Empty(peers.EventTargets(true));
        Assert.Equal(new[] { 5, 7 }, peers.EventTargets(false).OrderBy(x => x));
    }

    [Fact]
    public void OldPeer_StillGetsTheEvent()
    {
        var peers = new PeerTable();
        peers.Set(5, Handshake.Encode(true, true));
        peers.Set(7, Handshake.Encode(false, true));
        Assert.True(peers.Set(9, Handshake.Encode(false)));
        Assert.Equal(2, peers.RideCount);
        Assert.False(peers.Rides(9));
        Assert.Equal(new[] { 9 }, peers.EventTargets(true));
        Assert.Equal(new[] { 5, 7, 9 }, peers.EventTargets(false).OrderBy(x => x));
    }

    [Fact]
    public void RideFlagFlip_IsAChange()
    {
        var peers = new PeerTable();
        peers.Set(5, Handshake.Encode(true));
        Assert.Equal(new[] { 5 }, peers.EventTargets(true));
        Assert.True(peers.Set(5, Handshake.Encode(true, true)));
        Assert.True(peers.Rides(5));
        Assert.Empty(peers.EventTargets(true));
        Assert.False(peers.Set(5, Handshake.Encode(true, true)));
        Assert.True(peers.Set(5, Handshake.Encode(true)));
        Assert.False(peers.Rides(5));
        Assert.Equal(0, peers.RideCount);
        Assert.Equal(new[] { 5 }, peers.EventTargets(true));
    }

    [Fact]
    public void RemoveAndClear_UpdateRides()
    {
        var peers = new PeerTable();
        peers.Set(5, Handshake.Encode(true, true));
        peers.Set(6, Handshake.Encode(true));
        peers.Set(7, Handshake.Encode(false, true));
        Assert.True(peers.Remove(5));
        Assert.Equal(1, peers.RideCount);
        Assert.False(peers.Rides(5));
        Assert.Equal(new[] { 6 }, peers.EventTargets(true));
        peers.Clear();
        Assert.Equal(0, peers.RideCount);
        Assert.Empty(peers.EventTargets(true));
        Assert.Empty(peers.EventTargets(false));
    }
}

public class RemotePoseStreamTests
{
    static byte[] Encoded(ushort seq, Vector3 hand)
    {
        var p = new PosePacket
        {
            Flags = PoseFlags.RightHand | PoseFlags.VrActive,
            Sequence = seq,
            RightHandPosition = hand,
            RightHandRotation = Quaternion.Identity,
        };
        var buf = new byte[PoseCodec.MaxSize];
        int len = PoseCodec.Encode(p, buf);
        Array.Resize(ref buf, len);
        return buf;
    }

    [Fact]
    public void Accepts_ValidPacket()
    {
        var s = new RemotePoseStream();
        var data = Encoded(1, new Vector3(0.3f, 0.4f, 0.5f));
        Assert.Equal(PoseAccept.Accepted, s.Accept(data, data.Length, 1.0));
        Assert.True(s.Buffer.Sample(2.0, out var p));
        TestUtil.Near(new Vector3(0.3f, 0.4f, 0.5f), p.RightHandPosition, 0.002f);
        Assert.Equal(1.0, s.LastAcceptTime);
    }

    [Fact]
    public void Rejects_Malformed()
    {
        var s = new RemotePoseStream();
        Assert.Equal(PoseAccept.Malformed, s.Accept(null, 0, 1.0));
        Assert.Equal(PoseAccept.Malformed, s.Accept(new byte[] { 99, 0, 0, 0 }, 4, 1.1));
    }

    [Fact]
    public void Rejects_ImplausibleReach()
    {
        var s = new RemotePoseStream();
        var data = Encoded(1, new Vector3(0f, 0f, 20f));
        Assert.Equal(PoseAccept.Malformed, s.Accept(data, data.Length, 1.0));
    }

    [Fact]
    public void Rejects_OutOfOrder()
    {
        var s = new RemotePoseStream();
        var a = Encoded(5, Vector3.Zero);
        var b = Encoded(4, Vector3.Zero);
        Assert.Equal(PoseAccept.Accepted, s.Accept(a, a.Length, 1.0));
        Assert.Equal(PoseAccept.OutOfOrder, s.Accept(b, b.Length, 1.01));
    }

    [Fact]
    public void RateLimits_Flood()
    {
        var s = new RemotePoseStream();
        int accepted = 0,
            limited = 0;
        for (int i = 0; i < 1000; i++)
        {
            var d = Encoded((ushort)(i + 1), Vector3.Zero);
            var r = s.Accept(d, d.Length, 1.0 + i * 0.001); // 1000 packets in one second
            if (r == PoseAccept.Accepted)
                accepted++;
            if (r == PoseAccept.RateLimited)
                limited++;
        }
        Assert.InRange(
            accepted,
            1,
            RemotePoseStream.MaxPacketsPerSecond + RemotePoseStream.Burst + 1
        );
        Assert.True(limited > 900);
    }

    [Fact]
    public void RandomBytes_NeverThrow()
    {
        var rng = new Random(5);
        var s = new RemotePoseStream();
        var thrown = Record.Exception(() =>
        {
            for (int i = 0; i < 2000; i++)
            {
                var d = new byte[rng.Next(0, 80)];
                rng.NextBytes(d);
                if (d.Length > 0)
                    d[0] = PoseCodec.Version;
                s.Accept(d, rng.Next(-5, d.Length + 5), i * 0.05);
            }
        });
        Assert.Null(thrown);
    }
}

public class PoseRateTests
{
    [Theory]
    [InlineData(0, 25f)]
    [InlineData(1, 25f)]
    [InlineData(2, 25f)]
    [InlineData(3, 15.625f)]
    public void SmallLobbies_KeepTheConfiguredRate(int peers, float expected)
    {
        TestUtil.Near(expected, PoseRate.ForPeers(25, peers), 1e-3f);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void AllVrLobbies_StayWellUnderThePhotonRoomGuideline(int peers)
    {
        // Every VR player sends to every other PeakXR peer: rate * (1 + peers) messages each.
        int players = peers + 1;
        float total = players * PoseRate.ForPeers(30, peers) * (1 + peers);
        Assert.True(total <= 350f, $"{players} players: {total} msg/s");
    }

    [Fact]
    public void RateNeverDropsBelowTheFloor()
    {
        Assert.Equal(PoseRate.MinRate, PoseRate.ForPeers(30, 50));
        // PoseBuffer only learns packet gaps under 0.25 s.
        Assert.True(1f / PoseRate.MinRate < 0.25f);
    }

    [Fact]
    public void InterpolationDelay_CoversOneAndAHalfSendIntervals()
    {
        Assert.Equal(0.1, PoseRate.Delay(0.1, 0), 6);
        Assert.Equal(1.5 / PoseRate.MinRate, PoseRate.Delay(0.1, 7), 6);
    }

    [Fact]
    public void RideRate_CoversPunTicksWithinTheReceiverCap()
    {
        // The most PUN ticks a second at SerializationRate 30, with headroom under the receiver cap so the bucket
        // refills after a hitch drains its burst.
        Assert.True(PoseRate.RideRate >= 1000f / (1000 / 30 - 8));
        Assert.True(PoseRate.RideRate * 1.25f <= RemotePoseStream.MaxPacketsPerSecond);
    }
}

public class YawHistoryTests
{
    [Fact]
    public void Sample_Empty_ReturnsFalse()
    {
        Assert.False(new YawHistory().Sample(1.0, out _));
    }

    [Fact]
    public void Sample_InterpolatesBetweenFrames()
    {
        var h = new YawHistory();
        h.Push(1.0, 10f);
        h.Push(1.1, 30f);
        Assert.True(h.Sample(1.05, out float yaw));
        TestUtil.Near(20f, yaw);
    }

    [Fact]
    public void Sample_OutsideTheRange_HoldsTheNearestEnd()
    {
        var h = new YawHistory();
        h.Push(1.0, 10f);
        h.Push(1.1, 30f);
        Assert.True(h.Sample(0.5, out float early));
        TestUtil.Near(10f, early);
        Assert.True(h.Sample(2.0, out float late));
        TestUtil.Near(30f, late);
    }

    [Fact]
    public void Sample_KeepsUnwrappedYaw()
    {
        // lookValues.x accumulates past 360 like vanilla mouse look; a plain lerp is what the body sees too.
        var h = new YawHistory();
        h.Push(1.0, 350f);
        h.Push(1.1, 370f);
        Assert.True(h.Sample(1.05, out float yaw));
        TestUtil.Near(360f, yaw);
    }

    [Fact]
    public void Push_AfterAGap_ForgetsTheOldTurn()
    {
        var h = new YawHistory();
        h.Push(1.0, 0f);
        h.Push(1.0 + YawHistory.ResetAfter + 0.1, 90f);
        Assert.True(h.Sample(1.5, out float yaw));
        TestUtil.Near(90f, yaw);
    }

    [Fact]
    public void ManyFrames_StayBoundedAndSampleRecentHistory()
    {
        var h = new YawHistory();
        int frames = 10 * YawHistory.Capacity;
        for (int i = 0; i < frames; i++)
            h.Push(i / 144.0, i);
        Assert.True(h.Count <= YawHistory.Capacity);
        double now = (frames - 1) / 144.0;
        Assert.True(h.Sample(now - 0.1, out float yaw));
        TestUtil.Near((float)((now - 0.1) * 144.0), yaw, 1e-2f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeadTurn_WithStillHands_KeepsTheRemoteHandStill(bool bodyOffLook)
    {
        // The VR sender turns its head (and so lookValues.x) 90 degrees while its hand stays put in the world. The
        // receiver plays the pose 0.2 s late; rebuilt with the yaw of that same moment, the hand does not swing.
        // With the body off the look (it keeps heading 0 under the glance) the head is framed on the body and lands on
        // the eyes of the copy, which faces the look, while the hands keep to the look's frame and stay still.
        // The receiver's yaw is vanilla's: CharacterSyncer.Update (CharacterSyncer.cs:132-141) lerps from the yaw
        // shown at each package to the received one over one serialization interval, so it trails the sender.
        const double delay = 0.2;
        const double interval = 1.0 / 30.0;
        var root = new Vector3(0f, 1f, 0f);
        var hand = new Vector3(0.3f, 1.2f, 0.4f);
        var eyes = new Vector3(0f, 0.62f, 0.14f);
        var poses = new PoseBuffer { Delay = delay };
        var yaws = new YawHistory();
        var uncompensated = new YawHistory();
        float shown = 0f,
            from = 0f,
            to = 0f;
        double since = 0.0;
        float swingWithCurrentYaw = 0f,
            swingUncompensated = 0f;
        for (int frame = 0; frame <= 90; frame++)
        {
            double t = frame / 90.0;
            float yaw = (float)Math.Min(90.0, t * 360.0); // a quarter turn in 0.25 s
            float heading = bodyOffLook ? 0f : yaw;
            // The package is read before the frame's Update (OnDeserialize resets the clock, Update then adds dt).
            if (frame % 3 == 0)
            {
                var world = new PosePacket
                {
                    Flags = PoseFlags.Head | PoseFlags.RightHand | PoseFlags.VrActive,
                    Sequence = (ushort)(frame + 1),
                    HeadPosition = root + UnityQuat.Rotate(UnityQuat.Euler(0f, heading, 0f), eyes),
                    HeadRotation = UnityQuat.Euler(0f, yaw, 0f),
                    RightHandPosition = hand,
                    RightHandRotation = Quaternion.Identity,
                };
                poses.Push(PoseFrame.ToLocal(world, root, yaw, heading), t);
                from = shown;
                to = yaw;
                since = 0.0;
            }
            since += 1.0 / 90.0;
            shown = from + (to - from) * (float)Math.Min(1.0, since / interval);
            yaws.Push(t, shown);
            uncompensated.Push(t, shown);
            if (t < delay)
                continue;
            Assert.True(poses.Sample(t, out var local));
            Assert.True(
                yaws.Sample(
                    PoseRate.YawSampleTime(t, delay, PoseRate.SyncerLag(interval, 1.0 / 90.0)),
                    out float pastYaw
                )
            );
            var copy = PoseFrame.ToWorld(local, root, pastYaw, shown);
            TestUtil.Near(hand, copy.RightHandPosition, 0.03f);
            TestUtil.Near(
                root + UnityQuat.Rotate(UnityQuat.Euler(0f, shown, 0f), eyes),
                copy.HeadPosition,
                0.01f
            );
            Assert.True(uncompensated.Sample(t - delay, out float staleYaw));
            swingUncompensated = Math.Max(
                swingUncompensated,
                Vector3.Distance(hand, PoseFrame.ToWorld(local, root, staleYaw).RightHandPosition)
            );
            swingWithCurrentYaw = Math.Max(
                swingWithCurrentYaw,
                Vector3.Distance(hand, PoseFrame.ToWorld(local, root, shown).RightHandPosition)
            );
        }
        // The old rebuild (the receiver's current yaw) swung the hand by tens of centimetres, and reading the yaw at
        // the playback moment without the syncer's lag left it a serialization interval (12 degrees here) behind.
        Assert.True(swingWithCurrentYaw > 0.2f, $"swing {swingWithCurrentYaw}");
        Assert.True(swingUncompensated > 0.06f, $"uncompensated swing {swingUncompensated}");
    }
}

public class HandshakeCompatTests
{
    const int VrBit = 1 << 16;

    [Fact]
    public void SameMajor_AnyMinor_IsAPeer()
    {
        var peers = new PeerTable();
        Assert.True(peers.Set(5, Handshake.Protocol | (3 << 8) | VrBit));
        Assert.True(peers.IsVr(5));
    }

    [Fact]
    public void ReservedHighBits_AreIgnored()
    {
        var peers = new PeerTable();
        Assert.True(peers.Set(5, Handshake.Encode(true) | (1 << 24)));
        Assert.True(peers.IsVr(5));
    }

    [Fact]
    public void OtherMajor_IsAMismatchWithTheProtocolSeen()
    {
        Assert.True(Handshake.Mismatch(2 | VrBit, out int seen));
        Assert.Equal(2, seen);
        Assert.False(new PeerTable().Set(5, 2 | VrBit));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1")]
    [InlineData(0)]
    public void VanillaOrGarbage_IsNoMismatch(object value)
    {
        Assert.False(Handshake.Mismatch(value, out _));
    }

    [Fact]
    public void Compatible_IsNoMismatch()
    {
        Assert.False(Handshake.Mismatch(Handshake.Encode(true), out _));
        Assert.False(Handshake.Mismatch(Handshake.Protocol | (7 << 8), out _));
    }
}

public class PoseSignatureTests
{
    static byte[] Encoded(PoseFlags flags, int extra = 0)
    {
        var p = new PosePacket
        {
            Flags = flags,
            Sequence = 1,
            RightHandPosition = new Vector3(0.2f, 0.3f, 0.4f),
            RightHandRotation = Quaternion.Identity,
        };
        var buf = new byte[PoseCodec.MaxSize + extra];
        int len = PoseCodec.Encode(p, buf);
        Array.Resize(ref buf, len + extra);
        return buf;
    }

    [Fact]
    public void TrailingExtensionBytes_AreIgnored()
    {
        // A later minor version appends data after the known parts; this build still reads the parts.
        var data = Encoded(PoseFlags.RightHand | PoseFlags.VrActive, extra: 6);
        var s = new RemotePoseStream();
        Assert.Equal(PoseAccept.Accepted, s.Accept(data, data.Length, 1.0));
    }

    [Fact]
    public void WithoutTheVrActiveBit_IsNotAPosePacket()
    {
        // Every sender sets VrActive: another mod's byte[] on event 151 that starts with 1 rarely does.
        var data = Encoded(PoseFlags.RightHand);
        Assert.Equal(PoseAccept.Malformed, new RemotePoseStream().Accept(data, data.Length, 1.0));
    }

    [Fact]
    public void Oversized_IsNotAPosePacket()
    {
        var data = Encoded(
            PoseFlags.RightHand | PoseFlags.VrActive,
            extra: PoseCodec.MaxPacketSize
        );
        Assert.Equal(PoseAccept.Malformed, new RemotePoseStream().Accept(data, data.Length, 1.0));
    }

    [Fact]
    public void MaxPacketSize_LeavesRoomForExtensions()
    {
        Assert.True(PoseCodec.MaxPacketSize > PoseCodec.MaxSize);
    }
}

/// <summary>The pack's hand (#257) through the frame, the blend, the send gate and the receive stream.</summary>
public class PosePackHandFlowTests
{
    static PosePacket Hand(byte pack) =>
        new()
        {
            Flags = PoseFlags.RightHand | PoseFlags.VrActive,
            RightHandPosition = new Vector3(0.2f, 0.3f, 0.4f),
            RightHandRotation = Quaternion.Identity,
            PackHand = pack,
        };

    static byte[] Encoded(ushort seq, byte pack)
    {
        var p = Hand(pack);
        p.Sequence = seq;
        var buf = new byte[PoseCodec.MaxEncodedSize];
        int len = PoseCodec.Encode(p, buf);
        Array.Resize(ref buf, len);
        return buf;
    }

    [Fact]
    public void TheFrameConversionsKeepThePackHand()
    {
        var root = new Vector3(1f, 2f, 3f);
        var local = PoseFrame.ToLocal(Hand(1), root, 40f, 10f);
        Assert.Equal(1, local.PackHand);
        Assert.Equal(1, PoseFrame.ToWorld(local, root, 40f, 10f).PackHand);
        Assert.Equal(1, PoseFrame.ToWorld(local, root, 40f).PackHand);
    }

    [Fact]
    public void LerpSwitchesThePackHandAtHalfway()
    {
        Assert.Equal(1, PoseBlend.Lerp(Hand(1), Hand(2), 0.25f).PackHand);
        Assert.Equal(2, PoseBlend.Lerp(Hand(1), Hand(2), 0.75f).PackHand);
    }

    [Fact]
    public void APackHandChangeAloneIsWorthSending() =>
        Assert.True(PoseBlend.Differs(Hand(0), Hand(2), 0.005f, 1f, 0.02f));

    [Fact]
    public void LatestPackHand_IsZeroBeforeAnyPacket() =>
        Assert.Equal(0, new RemotePoseStream().LatestPackHand);

    [Fact]
    public void LatestPackHand_FollowsTheNewestAcceptedPacket()
    {
        var s = new RemotePoseStream();
        var a = Encoded(1, 2);
        Assert.Equal(PoseAccept.Accepted, s.Accept(a, a.Length, 1.0));
        Assert.Equal(2, s.LatestPackHand);
        var b = Encoded(2, 0);
        Assert.Equal(PoseAccept.Accepted, s.Accept(b, b.Length, 1.03));
        Assert.Equal(0, s.LatestPackHand);
    }

    [Fact]
    public void LatestPackHand_IgnoresMalformedAndOutOfOrderPackets()
    {
        var s = new RemotePoseStream();
        var a = Encoded(5, 1);
        Assert.Equal(PoseAccept.Accepted, s.Accept(a, a.Length, 1.0));

        var old = Encoded(4, 2);
        Assert.Equal(PoseAccept.OutOfOrder, s.Accept(old, old.Length, 1.03));
        Assert.Equal(1, s.LatestPackHand);

        var bad = Encoded(6, 2);
        bad[0] = 99;
        Assert.Equal(PoseAccept.Malformed, s.Accept(bad, bad.Length, 1.06));
        var noVr = Hand(2);
        noVr.Flags &= ~PoseFlags.VrActive;
        noVr.Sequence = 7;
        var buf = new byte[PoseCodec.MaxEncodedSize];
        int len = PoseCodec.Encode(noVr, buf);
        Assert.Equal(PoseAccept.Malformed, s.Accept(buf, len, 1.09));
        Assert.Equal(1, s.LatestPackHand);
    }
}

public class PoseGripChoiceBlendTests
{
    static PosePacket Hand(sbyte grip) =>
        new()
        {
            Flags = PoseFlags.RightHand,
            RightHandPosition = new Vector3(0, 1, 0),
            RightHandRotation = Quaternion.Identity,
            GripChoice = grip,
        };

    [Fact]
    public void Differs_WhenOnlyTheChoiceChanges()
    {
        Assert.True(PoseBlend.Differs(Hand(0), Hand(6), 0.005f, 1f, 0.02f));
        Assert.False(PoseBlend.Differs(Hand(6), Hand(6), 0.005f, 1f, 0.02f));
    }

    [Fact]
    public void Lerp_CarriesTheChoiceOfTheFrameItCopies()
    {
        Assert.Equal(3, PoseBlend.Lerp(Hand(3), Hand(-7), 0.25f).GripChoice);
        Assert.Equal(-7, PoseBlend.Lerp(Hand(3), Hand(-7), 0.75f).GripChoice);
    }

    [Fact]
    public void ToLocalAndToWorld_KeepTheChoice()
    {
        var p = Hand(-12);
        var local = PoseFrame.ToLocal(p, new Vector3(4f, 0f, 2f), 30f, 10f);
        Assert.Equal(-12, local.GripChoice);
        Assert.Equal(-12, PoseFrame.ToWorld(local, Vector3.Zero, 30f, 50f).GripChoice);
    }
}

/// <summary>Eye gaze (#303) through the handshake, the peer table, the send gate and the receive stream.</summary>
public class PoseGazeFlowTests
{
    const float Eps = EyeGaze.SendEpsilon;

    static PosePacket Hand(Vector2? gaze) =>
        new()
        {
            Flags = PoseFlags.RightHand | PoseFlags.VrActive,
            RightHandPosition = new Vector3(0.2f, 0.3f, 0.4f),
            RightHandRotation = Quaternion.Identity,
            HasGaze = gaze.HasValue,
            Gaze = gaze ?? Vector2.Zero,
        };

    /// <summary>Head-local gaze <paramref name="deg"/> degrees to the right.</summary>
    static Vector2 Right(float deg) => new(MathF.Sin(deg * UnityQuat.Deg2Rad), 0f);

    static byte[] Encoded(ushort seq, Vector2? gaze)
    {
        var p = Hand(gaze);
        p.Sequence = seq;
        var buf = new byte[PoseCodec.MaxEncodedSize];
        int len = PoseCodec.Encode(p, buf);
        Array.Resize(ref buf, len);
        return buf;
    }

    [Fact]
    public void Handshake_GazeBit_RoundTrips()
    {
        Assert.Equal(1 << 18, Handshake.GazeBit);
        Assert.True(
            Handshake.TryParse(
                Handshake.Encode(true, false, true),
                out int protocol,
                out bool vr,
                out bool rides,
                out bool gaze
            )
        );
        Assert.Equal(Handshake.Protocol, protocol);
        Assert.True(vr);
        Assert.False(rides);
        Assert.True(gaze);
        Assert.True(
            Handshake.TryParse(Handshake.Encode(false, true), out _, out vr, out rides, out gaze)
        );
        Assert.False(vr);
        Assert.True(rides);
        Assert.False(gaze);
        Assert.Equal(Handshake.Encode(true, true), Handshake.Encode(true, true, false));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void Handshake_GazeBit_InvisibleToReleasedBuilds(bool vr, bool rides)
    {
        // The parse released builds run: mask the low 16 bits, read bits 16 and 17.
        int raw = Handshake.Encode(vr, rides, true);
        Assert.True(raw > 0);
        int protocol = raw & 0xFFFF;
        Assert.Equal(Handshake.Protocol, protocol);
        Assert.Equal(vr, (raw & (1 << 16)) != 0);
        Assert.Equal(rides, (raw & (1 << 17)) != 0);
        Assert.True(Handshake.Compatible(protocol));
        Assert.Equal(Handshake.Encode(vr, rides) | (1 << 18), raw);
    }

    [Fact]
    public void PeerTable_GazeCount_FollowsSetRemoveClearAndFlips()
    {
        var peers = new PeerTable();
        Assert.Equal(0, peers.GazeCount);
        Assert.True(peers.Set(5, Handshake.Encode(true, true, true)));
        Assert.True(peers.Set(6, Handshake.Encode(false, false, true)));
        Assert.True(peers.Set(7, Handshake.Encode(true, true)));
        Assert.Equal(2, peers.GazeCount);
        Assert.Equal(2, peers.RideCount);

        Assert.False(peers.Set(5, Handshake.Encode(true, true, true)));
        Assert.True(peers.Set(5, Handshake.Encode(true, true)));
        Assert.Equal(1, peers.GazeCount);
        Assert.True(peers.Set(7, Handshake.Encode(true, true, true)));
        Assert.Equal(2, peers.GazeCount);
        Assert.Equal(2, peers.RideCount);

        Assert.True(peers.Remove(6));
        Assert.Equal(1, peers.GazeCount);
        Assert.True(peers.Set(7, null));
        Assert.Equal(0, peers.GazeCount);
        peers.Set(8, Handshake.Encode(true, false, true));
        Assert.Equal(1, peers.GazeCount);
        peers.Clear();
        Assert.Equal(0, peers.GazeCount);
    }

    [Fact]
    public void Stream_HoldsTheGazeThroughGazelessPackets_ThenGoesStale()
    {
        var s = new RemotePoseStream();
        Assert.False(s.Gaze.TryGet(1.0, out _));
        var a = Encoded(1, Right(10f));
        Assert.Equal(PoseAccept.Accepted, s.Accept(a, a.Length, 1.0));
        var blink = Encoded(2, null);
        Assert.Equal(PoseAccept.Accepted, s.Accept(blink, blink.Length, 1.25));
        Assert.True(s.Gaze.TryGet(1.5, out var g));
        TestUtil.Near(Right(10f).X, g.X, 1f / 127f);
        Assert.False(s.Gaze.TryGet(1.5 + 0.01, out _));
    }

    [Fact]
    public void Stream_TheNewestGazeWins()
    {
        var s = new RemotePoseStream();
        var a = Encoded(1, Right(10f));
        var b = Encoded(2, Right(-20f));
        s.Accept(a, a.Length, 1.0);
        s.Accept(b, b.Length, 1.1);
        Assert.True(s.Gaze.TryGet(1.1, out var g));
        Assert.True(g.X < -0.3f, $"got {g}");
    }

    [Fact]
    public void Stream_AnOutOfOrderPacket_LeavesTheGaze()
    {
        var s = new RemotePoseStream();
        var a = Encoded(5, Right(10f));
        Assert.Equal(PoseAccept.Accepted, s.Accept(a, a.Length, 1.0));
        var old = Encoded(4, Right(-20f));
        Assert.Equal(PoseAccept.OutOfOrder, s.Accept(old, old.Length, 1.1));
        Assert.True(s.Gaze.TryGet(1.1, out var g));
        Assert.True(g.X > 0f, $"got {g}");
    }

    [Fact]
    public void Stream_ADuplicateSequence_DoesNotRefreshTheHold()
    {
        var s = new RemotePoseStream();
        var a = Encoded(5, Right(10f));
        Assert.Equal(PoseAccept.Accepted, s.Accept(a, a.Length, 1.0));
        Assert.Equal(PoseAccept.OutOfOrder, s.Accept(a, a.Length, 1.4));
        Assert.False(s.Gaze.TryGet(1.0 + EyeGaze.HoldSeconds + 0.01, out _));
    }

    [Fact]
    public void Differs_ByDefault_IgnoresGaze()
    {
        Assert.False(PoseBlend.Differs(Hand(Right(0f)), Hand(Right(20f)), 0.005f, 1f, 0.02f));
        Assert.False(PoseBlend.Differs(Hand(null), Hand(Right(20f)), 0.005f, 1f, 0.02f));
    }

    [Fact]
    public void Differs_WithTheGazeEpsilon_SeesAGazeChangeOrFlip()
    {
        Assert.True(PoseBlend.Differs(Hand(Right(0f)), Hand(Right(3f)), 0.005f, 1f, 0.02f, Eps));
        Assert.False(PoseBlend.Differs(Hand(Right(0f)), Hand(Right(1f)), 0.005f, 1f, 0.02f, Eps));
        Assert.True(PoseBlend.Differs(Hand(null), Hand(Right(0f)), 0.005f, 1f, 0.02f, Eps));
        Assert.True(PoseBlend.Differs(Hand(Right(0f)), Hand(null), 0.005f, 1f, 0.02f, Eps));
        Assert.False(PoseBlend.Differs(Hand(null), Hand(null), 0.005f, 1f, 0.02f, Eps));
    }

    [Fact]
    public void SendGate_WithAGazeEpsilon_SendsAGazeChangeBeforeTheKeepalive()
    {
        var gate = new PoseSendGate { Rate = PoseRate.RideRate, GazeEpsilon = Eps };
        Assert.True(gate.ShouldSend(0.0, Hand(Right(0f))));
        gate.MarkSent(0.0, Hand(Right(0f)));
        Assert.False(gate.ShouldSend(0.05, Hand(Right(1f))));
        Assert.True(gate.ShouldSend(0.05, Hand(Right(5f))));

        var plain = new PoseSendGate { Rate = PoseRate.RideRate };
        plain.MarkSent(0.0, Hand(Right(0f)));
        Assert.False(plain.ShouldSend(0.05, Hand(Right(5f))));
    }
}
