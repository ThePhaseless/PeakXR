using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PeakXR.Core.Tests;

/// <summary>Writes GLB bytes from a JSON string and a BIN payload, so GLB fixtures are built in code.</summary>
internal static class GlbBuilder
{
    public static byte[] Build(string json, byte[] bin)
    {
        var jsonBytes = Pad(Encoding.UTF8.GetBytes(json), (byte)' ');
        var binBytes = bin == null ? null : Pad(bin, 0);
        int length = 12 + 8 + jsonBytes.Length + (binBytes == null ? 0 : 8 + binBytes.Length);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(0x46546C67u); // "glTF"
        w.Write(2u);
        w.Write((uint)length);
        w.Write((uint)jsonBytes.Length);
        w.Write(0x4E4F534Au); // "JSON"
        w.Write(jsonBytes);
        if (binBytes != null)
        {
            w.Write((uint)binBytes.Length);
            w.Write(0x004E4942u); // "BIN\0"
            w.Write(binBytes);
        }
        w.Flush();
        return ms.ToArray();
    }

    static byte[] Pad(byte[] data, byte fill)
    {
        var padded = new byte[(data.Length + 3) & ~3];
        Array.Fill(padded, fill);
        Array.Copy(data, padded, data.Length);
        return padded;
    }

    /// <summary>Little-endian BIN bytes from floats, ints (as u32), ushorts and bytes, in order.</summary>
    public static byte[] Bin(params object[] values)
    {
        var bytes = new List<byte>();
        foreach (var v in values)
        {
            switch (v)
            {
                case float f:
                    bytes.AddRange(BitConverter.GetBytes(f));
                    break;
                case int i:
                    bytes.AddRange(BitConverter.GetBytes((uint)i));
                    break;
                case ushort s:
                    bytes.AddRange(BitConverter.GetBytes(s));
                    break;
                case byte b:
                    bytes.Add(b);
                    break;
                default:
                    throw new ArgumentException("unsupported value " + v);
            }
        }
        return bytes.ToArray();
    }
}
