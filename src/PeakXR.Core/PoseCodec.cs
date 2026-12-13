using System;
using System.Numerics;

namespace PeakXR.Core;

[Flags]
public enum PoseFlags : byte
{
    None = 0,
    Head = 1 << 0,
    LeftHand = 1 << 1,
    RightHand = 1 << 2,
    Fingers = 1 << 3,

    /// <summary>Reserved: no build sets or reads it (it was Seated, which no build ever sent, #169 F12); a version 1
    /// decoder ignores it as it does bits 6 and 7, so a future pure flag may take it.</summary>
#pragma warning disable CA1700 // the bit is on the wire, so it keeps its slot under a name that says it is free
    Reserved4 = 1 << 4,
#pragma warning restore CA1700

    VrActive = 1 << 5,

    /// <summary>The held item sits in the left hand (mirrored hold). Pure flag: adds no payload bytes.</summary>
    ItemInLeftHand = 1 << 6,

    /// <summary>The free hand also grips the held item. Pure flag: adds no payload bytes.</summary>
    TwoHandHold = 1 << 7,
}

/// <summary>
/// Networked avatar pose. Positions are relative to the character root in metres; rotations are
/// relative to the character root too. Flags say which parts are present.
/// </summary>
public struct PosePacket
{
    public PoseFlags Flags;
    public ushort Sequence;
    public Vector3 HeadPosition;
    public Quaternion HeadRotation;
    public Vector3 LeftHandPosition;
    public Quaternion LeftHandRotation;
    public Vector3 RightHandPosition;
    public Quaternion RightHandRotation;
    public FingerCurls LeftFingers;
    public FingerCurls RightFingers;

    /// <summary>Trailing extension (<see cref="PoseCodec.AimSize"/> bytes): each controller's aim pose relative to its
    /// grip, so a peer lays a held barrel along the sender's real aim (#26).</summary>
    public bool HasAim;
    public Quaternion LeftAimInGrip;
    public Quaternion RightAimInGrip;

    /// <summary>Trailing extension bit 1 (<see cref="PoseCodec.GripSize"/> byte): the main grip the holder chose, in
    /// centimetres along the item's grip line from its default grip (on the Cursed Skull, 1 is the jaw). 0 is the default
    /// grip and sends no byte. It comes off the network, so receivers clamp it to the item's own range.</summary>
    public sbyte GripChoice;

    /// <summary>Extension bit 2: the hand carrying the wearer's own pack beside a held item (0 none, 1 left, 2 right), so
    /// a modded peer draws the pack at that hand while vanilla peers keep seeing it on the back (#257). A decoder
    /// turns any other value into 0.</summary>
    public byte PackHand;

    /// <summary>Extension bits 3 and 4 (<see cref="PoseCodec.GazeSize"/> bytes): where the sender's eyes look, in the head's
    /// frame (x right, y up), clamped to the <see cref="EyeGaze.MaxDegrees"/> cone (#303). The only eye data on the wire;
    /// it is relative to the head, so the frame conversions leave it alone.</summary>
    public bool HasGaze;
    public Vector2 Gaze;

    /// <summary>Extension bits 5 and 6 (<see cref="PoseCodec.BendSize"/> bytes): how far the sender's own avatar bends now
    /// (<see cref="BodyLean.ToBend"/>, degrees over its own chest's facing), so a copy bends exactly as the player does (#346).
    /// Zero is sent too: an upright player is told from a build that says nothing. It is relative to the body, so the
    /// frame conversions leave it alone.</summary>
    public bool HasBend;
    public Vector2 Bend;

    public bool HasHead => (Flags & PoseFlags.Head) != 0;
    public bool HasLeftHand => (Flags & PoseFlags.LeftHand) != 0;
    public bool HasRightHand => (Flags & PoseFlags.RightHand) != 0;
    public bool HasFingers => (Flags & PoseFlags.Fingers) != 0;
    public bool VrActive => (Flags & PoseFlags.VrActive) != 0;
    public bool ItemInLeftHand => (Flags & PoseFlags.ItemInLeftHand) != 0;
    public bool TwoHandHold => (Flags & PoseFlags.TwoHandHold) != 0;
}

/// <summary>
/// Compact little-endian binary codec for <see cref="PosePacket"/>.
/// Layout: version (1), flags (1), sequence (2), then only the parts present, in order:
/// head, left hand, right hand (each: 3 x int16 millimetres + 4-byte smallest-three rotation),
/// fingers (5 bytes left, 5 bytes right, 0..255): 44 bytes with every part (<see cref="MaxSize"/>). The trailing
/// extension (aim, grip, pack hand, eye gaze, bend) brings the longest packet to 59 bytes (<see cref="MaxEncodedSize"/>).
/// </summary>
/// <remarks>
/// <see cref="Version"/> stays 1 for the hold bits (<see cref="PoseFlags.ItemInLeftHand"/>,
/// <see cref="PoseFlags.TwoHandHold"/>): they are pure flags that add no payload, and <see cref="SizeFor"/>
/// only counts the part bits, so a version 1 decoder that predates them reads the same parts from the same
/// offsets and simply ignores bits 6 and 7. Bumping the version would make those peers drop every packet.
/// Bump it only when the existing bytes change meaning (it is the handshake's major version).
/// <para>Bits 0-3 and 5-7 are taken; bit 4 is reserved and payload-free (see <see cref="PoseFlags.Reserved4"/>).
/// Anything that adds bytes goes after the parts as trailing data, announced by a
/// handshake minor version (<see cref="Handshake"/>): <see cref="Decode"/> reads only <see cref="SizeFor"/> bytes and
/// ignores the rest, and receivers accept packets up to <see cref="MaxPacketSize"/>. Start such data with an
/// extension flags byte so later additions can follow it.</para>
/// <para>Extension byte bit 0 (<see cref="AimSize"/>): the left then right aim-in-grip rotations, 4 bytes each. Every
/// released build (0.1.0 on) reads only the parts and accepts the longer packet, so no minor bump is needed: a
/// minor bump would split this build from the released ones, which compare all 16 handshake bits.</para>
/// <para>Bit order rule: the extension flags byte is followed by the bytes of each set bit, in bit order. Bit 0 carries 8
/// bytes; every bit above 0 carries exactly one byte, so a decoder skips the byte of a set bit it does not know and
/// still finds the later ones. A part cut short ends the read: the place of what follows it is unknown.</para>
/// <para>Extension byte bit 1 (<see cref="GripSize"/>): the chosen grip, one signed byte after the aim (or straight after
/// the extension byte when bit 0 is clear). A grip-only packet is two bytes longer than the parts, too short for the aim,
/// so a build that reads only bit 0 sees no aim in it and reads the aim from a packet with both; no minor bump either.</para>
/// <para>Extension byte bit 2 (<see cref="PackSize"/>): <see cref="PosePacket.PackHand"/>, one byte after the aim and
/// bit 1's byte, whichever of them are there. A released decoder checks only bit 0 and a length of at least
/// <see cref="AimSize"/>, so a grip and pack extension without the aim (at most three bytes) reads as no aim and one
/// with the aim as the same aim. A build that reads bits 0 and 1 finds the grip byte where it always was and ignores
/// the byte after it.</para>
/// <para>Extension byte bits 3 and 4 (<see cref="GazeSize"/>): <see cref="PosePacket.Gaze"/> x then y, one signed byte
/// each (127ths), after the pack byte. They are sent only while a peer announced <see cref="Handshake.GazeBit"/> and
/// carry only the clamped head-relative eye direction. A released decoder reads none of it: a gaze-only extension is
/// three bytes, too short for the aim, and builds that read bits 0 to 2 stop at the pack byte.</para>
/// <para>Extension byte bits 5 and 6 (<see cref="BendSize"/>): <see cref="PosePacket.Bend"/> x then y, one signed byte each
/// (<see cref="BendUnit"/> degrees), after the gaze. No handshake bit: every older decoder stops before them and bends its
/// copy for the head as it always did, and everything above bit 0 together is seven bytes, still too short for the aim.
/// Bit 7 is the last free one: keep it for a second flags byte.</para>
/// </remarks>
public static class PoseCodec
{
    public const byte Version = 1;
    const int HeaderSize = 4;
    const int PartSize = 10;
    const int FingersSize = 2 * FingerCurls.Count;
    public const int MaxSize = HeaderSize + 3 * PartSize + FingersSize;

    const byte AimBit = 1;
    const byte GripBit = 2;

    /// <summary>Extension bit 2: <see cref="PosePacket.PackHand"/>.</summary>
    public const byte PackBit = 4;

    /// <summary>Extension bit 3: <see cref="PosePacket.Gaze"/> x.</summary>
    public const byte GazeXBit = 8;

    /// <summary>Extension bit 4: <see cref="PosePacket.Gaze"/> y.</summary>
    public const byte GazeYBit = 16;

    /// <summary>Extension bit 5: <see cref="PosePacket.Bend"/> x.</summary>
    public const byte BendXBit = 32;

    /// <summary>Extension bit 6: <see cref="PosePacket.Bend"/> y.</summary>
    public const byte BendYBit = 64;

    /// <summary>Degrees per step of a bend byte: 63.5 at most, past <see cref="BodyLean.MaxForwardDeg"/>.</summary>
    public const float BendUnit = 0.5f;

    /// <summary>Trailing bytes the aim offsets take: the extension flags byte and two rotations.</summary>
    public const int AimSize = 1 + AimBytes;

    const int AimBytes = 2 * 4;

    /// <summary>Trailing bytes the chosen grip takes after the extension byte and any aim.</summary>
    public const int GripSize = 1;

    /// <summary>Bytes <see cref="PosePacket.PackHand"/> adds after the aim and the chosen grip.</summary>
    public const int PackSize = 1;

    /// <summary>Bytes the eye gaze adds after the pack hand: x and y, one byte each.</summary>
    public const int GazeSize = 2;

    /// <summary>Bytes the bend adds after the gaze: x and y, one byte each.</summary>
    public const int BendSize = 2;

    /// <summary>Longest packet this build encodes: every part, the aim offsets, the chosen grip, the pack hand, the gaze and
    /// the bend.</summary>
    public const int MaxEncodedSize = MaxSize + AimSize + GripSize + PackSize + GazeSize + BendSize;

    /// <summary>Largest packet a receiver accepts: <see cref="MaxSize"/> plus room for trailing extension data.</summary>
    public const int MaxPacketSize = 128;

    const float InvSqrt2 = 0.70710678f;
    const int RotBits = 10;
    const int RotMax = (1 << RotBits) - 1;

    /// <summary>Encodes into <paramref name="buffer"/> at index 0. Returns the length, or 0 if the buffer is too small.</summary>
    public static int Encode(in PosePacket p, byte[] buffer)
    {
        bool grip = p.GripChoice != 0;
        bool hasPack = p.PackHand != 0;
        bool ext = p.HasAim || grip || hasPack || p.HasGaze || p.HasBend;
        int size =
            SizeFor(p.Flags)
            + (ext ? 1 : 0)
            + (p.HasAim ? AimBytes : 0)
            + (grip ? GripSize : 0)
            + (hasPack ? PackSize : 0)
            + (p.HasGaze ? GazeSize : 0)
            + (p.HasBend ? BendSize : 0);
        if (buffer == null || buffer.Length < size)
            return 0;

        buffer[0] = Version;
        buffer[1] = (byte)p.Flags;
        WriteU16(buffer, 2, p.Sequence);
        int o = HeaderSize;
        if (p.HasHead)
            o = WritePart(buffer, o, p.HeadPosition, p.HeadRotation);
        if (p.HasLeftHand)
            o = WritePart(buffer, o, p.LeftHandPosition, p.LeftHandRotation);
        if (p.HasRightHand)
            o = WritePart(buffer, o, p.RightHandPosition, p.RightHandRotation);
        if (p.HasFingers)
        {
            o = WriteFingers(buffer, o, p.LeftFingers);
            o = WriteFingers(buffer, o, p.RightFingers);
        }
        if (!ext)
            return o;
        buffer[o++] = (byte)(
            (p.HasAim ? AimBit : 0)
            | (grip ? GripBit : 0)
            | (hasPack ? PackBit : 0)
            | (p.HasGaze ? GazeXBit | GazeYBit : 0)
            | (p.HasBend ? BendXBit | BendYBit : 0)
        );
        if (p.HasAim)
        {
            WriteU32(buffer, o, PackRotation(p.LeftAimInGrip));
            WriteU32(buffer, o + 4, PackRotation(p.RightAimInGrip));
            o += AimBytes;
        }
        if (grip)
            buffer[o++] = (byte)p.GripChoice;
        if (hasPack)
            buffer[o++] = p.PackHand;
        if (p.HasGaze)
        {
            var g = EyeGaze.Clamp(p.Gaze);
            buffer[o++] = QuantizeGaze(g.X);
            buffer[o++] = QuantizeGaze(g.Y);
        }
        if (p.HasBend)
        {
            var b = BodyLean.ClampBend(p.Bend);
            buffer[o++] = unchecked((byte)(sbyte)MathF.Round(b.X / BendUnit));
            buffer[o++] = unchecked((byte)(sbyte)MathF.Round(b.Y / BendUnit));
        }
        return o;
    }

    /// <summary>
    /// Decodes the first <paramref name="length"/> bytes. Returns false for a null or short buffer or a
    /// different protocol version. Absent parts decode as zero position and identity rotation. Never throws.
    /// </summary>
    public static bool Decode(byte[] data, int length, out PosePacket p)
    {
        p = new PosePacket
        {
            HeadRotation = Quaternion.Identity,
            LeftHandRotation = Quaternion.Identity,
            RightHandRotation = Quaternion.Identity,
            LeftAimInGrip = Quaternion.Identity,
            RightAimInGrip = Quaternion.Identity,
        };
        if (data == null || length < HeaderSize || length > data.Length || data[0] != Version)
            return false;

        var flags = (PoseFlags)data[1];
        if (length < SizeFor(flags))
            return false;

        p.Flags = flags;
        p.Sequence = ReadU16(data, 2);
        int o = HeaderSize;
        if (p.HasHead)
            o = ReadPart(data, o, out p.HeadPosition, out p.HeadRotation);
        if (p.HasLeftHand)
            o = ReadPart(data, o, out p.LeftHandPosition, out p.LeftHandRotation);
        if (p.HasRightHand)
            o = ReadPart(data, o, out p.RightHandPosition, out p.RightHandRotation);
        if (p.HasFingers)
        {
            o = ReadFingers(data, o, out p.LeftFingers);
            o = ReadFingers(data, o, out p.RightFingers);
        }
        if (length > o)
            ReadExtension(data, length, o, ref p);
        return true;
    }

    /// <summary>Reads the trailing extension at <paramref name="o"/> by the bit order rule; a part cut short ends it.</summary>
    static void ReadExtension(byte[] data, int length, int o, ref PosePacket p)
    {
        int ext = data[o];
        int q = o + 1;
        if ((ext & AimBit) != 0)
        {
            if (length < o + AimSize)
                return;
            p.HasAim = true;
            p.LeftAimInGrip = UnpackRotation(ReadU32(data, q));
            p.RightAimInGrip = UnpackRotation(ReadU32(data, q + 4));
            q += AimBytes;
        }
        if ((ext & GripBit) != 0)
        {
            if (length <= q)
                return;
            p.GripChoice = (sbyte)data[q++];
        }
        if ((ext & PackBit) != 0)
        {
            if (length <= q)
                return;
            if (data[q] is 1 or 2)
                p.PackHand = data[q];
            q++;
        }
        const int gazeBits = GazeXBit | GazeYBit;
        const int bendBits = BendXBit | BendYBit;
        if ((ext & gazeBits) == gazeBits && length >= q + GazeSize)
        {
            p.HasGaze = true;
            p.Gaze = EyeGaze.Clamp(
                new Vector2(DequantizeGaze(data[q]), DequantizeGaze(data[q + 1]))
            );
        }
        q += ((ext & GazeXBit) != 0 ? 1 : 0) + ((ext & GazeYBit) != 0 ? 1 : 0);
        if ((ext & bendBits) == bendBits && length >= q + BendSize)
        {
            p.HasBend = true;
            p.Bend = BodyLean.ClampBend(
                new Vector2((sbyte)data[q] * BendUnit, (sbyte)data[q + 1] * BendUnit)
            );
        }
    }

    /// <summary>One gaze axis as a signed byte of 127ths; the value is already clamped to the cone.</summary>
    static byte QuantizeGaze(float v) => unchecked((byte)(sbyte)MathF.Round(v * 127f));

    /// <summary>-128 reads as -127, so both ends of the byte mean the same distance.</summary>
    static float DequantizeGaze(byte b) => Math.Max((sbyte)b, (sbyte)-127) / 127f;

    /// <summary>True when sequence <paramref name="a"/> is newer than <paramref name="b"/>, allowing for wraparound.</summary>
    public static bool IsNewer(ushort a, ushort b) => (short)(a - b) > 0;

    /// <summary>Encoded size for a packet with these flags.</summary>
    public static int SizeFor(PoseFlags flags)
    {
        int size = HeaderSize;
        if ((flags & PoseFlags.Head) != 0)
            size += PartSize;
        if ((flags & PoseFlags.LeftHand) != 0)
            size += PartSize;
        if ((flags & PoseFlags.RightHand) != 0)
            size += PartSize;
        if ((flags & PoseFlags.Fingers) != 0)
            size += FingersSize;
        return size;
    }

    static int WritePart(byte[] b, int o, Vector3 pos, Quaternion rot)
    {
        WriteU16(b, o, (ushort)ToMillimetres(pos.X));
        WriteU16(b, o + 2, (ushort)ToMillimetres(pos.Y));
        WriteU16(b, o + 4, (ushort)ToMillimetres(pos.Z));
        WriteU32(b, o + 6, PackRotation(rot));
        return o + PartSize;
    }

    static int ReadPart(byte[] b, int o, out Vector3 pos, out Quaternion rot)
    {
        pos = new Vector3(
            (short)ReadU16(b, o) * 0.001f,
            (short)ReadU16(b, o + 2) * 0.001f,
            (short)ReadU16(b, o + 4) * 0.001f
        );
        rot = UnpackRotation(ReadU32(b, o + 6));
        return o + PartSize;
    }

    static int WriteFingers(byte[] b, int o, FingerCurls c)
    {
        for (int i = 0; i < FingerCurls.Count; i++)
            b[o + i] = (byte)(FingerCurlMapper.Clamp01(c[i]) * 255f + 0.5f);
        return o + FingerCurls.Count;
    }

    static int ReadFingers(byte[] b, int o, out FingerCurls c)
    {
        c = default;
        for (int i = 0; i < FingerCurls.Count; i++)
            c[i] = b[o + i] / 255f;
        return o + FingerCurls.Count;
    }

    static short ToMillimetres(float metres)
    {
        if (float.IsNaN(metres))
            return 0;
        float mm = MathF.Round(metres * 1000f);
        return (short)Math.Clamp(mm, -32767f, 32767f);
    }

    /// <summary>
    /// Smallest-three: 2 bits for the index of the largest component (dropped, made positive),
    /// then the other three in order, 10 bits each over [-1/sqrt2, 1/sqrt2].
    /// </summary>
    static uint PackRotation(Quaternion q)
    {
        float lenSq = q.LengthSquared();
        if (!(lenSq > 1e-12f) || float.IsInfinity(lenSq))
            q = Quaternion.Identity;
        else
            q = Quaternion.Normalize(q);

        float x = q.X,
            y = q.Y,
            z = q.Z,
            w = q.W;
        int largest = 0;
        float max = MathF.Abs(x);
        if (MathF.Abs(y) > max)
        {
            largest = 1;
            max = MathF.Abs(y);
        }
        if (MathF.Abs(z) > max)
        {
            largest = 2;
            max = MathF.Abs(z);
        }
        if (MathF.Abs(w) > max)
        {
            largest = 3;
        }

        float sign = Component(q, largest) < 0f ? -1f : 1f;
        float a,
            b,
            c;
        switch (largest)
        {
            case 0:
                a = y;
                b = z;
                c = w;
                break;
            case 1:
                a = x;
                b = z;
                c = w;
                break;
            case 2:
                a = x;
                b = y;
                c = w;
                break;
            default:
                a = x;
                b = y;
                c = z;
                break;
        }
        return ((uint)largest << 30)
            | (Quantize(a * sign) << 20)
            | (Quantize(b * sign) << 10)
            | Quantize(c * sign);
    }

    static Quaternion UnpackRotation(uint bits)
    {
        int largest = (int)(bits >> 30);
        float a = Dequantize((bits >> 20) & RotMax);
        float b = Dequantize((bits >> 10) & RotMax);
        float c = Dequantize(bits & RotMax);
        float d = MathF.Sqrt(MathF.Max(0f, 1f - (a * a + b * b + c * c)));
        Quaternion q;
        switch (largest)
        {
            case 0:
                q = new Quaternion(d, a, b, c);
                break;
            case 1:
                q = new Quaternion(a, d, b, c);
                break;
            case 2:
                q = new Quaternion(a, b, d, c);
                break;
            default:
                q = new Quaternion(a, b, c, d);
                break;
        }
        return Quaternion.Normalize(q);
    }

    static float Component(Quaternion q, int i) =>
        i == 0 ? q.X
        : i == 1 ? q.Y
        : i == 2 ? q.Z
        : q.W;

    static uint Quantize(float v)
    {
        float t = (v / InvSqrt2 + 1f) * 0.5f * RotMax + 0.5f;
        return (uint)Math.Clamp((int)t, 0, RotMax);
    }

    static float Dequantize(uint u) => ((float)u / RotMax * 2f - 1f) * InvSqrt2;

    static void WriteU16(byte[] b, int o, ushort v)
    {
        b[o] = (byte)v;
        b[o + 1] = (byte)(v >> 8);
    }

    static ushort ReadU16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));

    static void WriteU32(byte[] b, int o, uint v)
    {
        b[o] = (byte)v;
        b[o + 1] = (byte)(v >> 8);
        b[o + 2] = (byte)(v >> 16);
        b[o + 3] = (byte)(v >> 24);
    }

    static uint ReadU32(byte[] b, int o) =>
        (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
}
