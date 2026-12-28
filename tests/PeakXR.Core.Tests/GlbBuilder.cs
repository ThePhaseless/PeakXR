using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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

    /// <summary>Little-endian BIN bytes from floats, ints (as u32), ushorts, bytes and byte arrays (images), in order.</summary>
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
                case byte[] block:
                    bytes.AddRange(block);
                    break;
                default:
                    throw new ArgumentException("unsupported value " + v);
            }
        }
        return bytes.ToArray();
    }

    /// <summary>One primitive of a made-up runtime model: a 4 mm triangle facing +Z round each centre.</summary>
    internal sealed record Mesh(params Vector3[] Centres)
    {
        public int Material { get; init; }
        public bool Normals { get; init; } = true;
    }

    /// <summary>A node of a made-up runtime model.</summary>
    internal sealed record Node(string Name, params Mesh[] Meshes)
    {
        public int Parent { get; init; } = -1;

        /// <summary>JSON, e.g. <c>"translation": [0, 0, 0.01]</c>.</summary>
        public string Transform { get; init; }
    }

    /// <summary>A GLB as runtimes hand them out: one mesh per node, UVs, two materials. Corner k of triangle t has the
    /// UV (t, k).</summary>
    public static byte[] Runtime(params Node[] nodes)
    {
        var bin = new List<byte>();
        var views = new List<string>();
        var accessors = new List<string>();
        var meshes = new List<string>();
        int Accessor(string type, int size, params float[] values)
        {
            views.Add(
                $"{{\"buffer\": 0, \"byteOffset\": {bin.Count}, \"byteLength\": {4 * values.Length}}}"
            );
            foreach (float v in values)
                bin.AddRange(BitConverter.GetBytes(v));
            accessors.Add(
                $"{{\"bufferView\": {views.Count - 1}, \"componentType\": 5126, \"count\": {values.Length / size}, \"type\": \"{type}\"}}"
            );
            return accessors.Count - 1;
        }
        string Primitive(Mesh m)
        {
            const float Half = 0.002f;
            int position = Accessor(
                "VEC3",
                3,
                m.Centres.SelectMany(c =>
                        new[]
                        {
                            c.X - Half,
                            c.Y - Half,
                            c.Z,
                            c.X + Half,
                            c.Y - Half,
                            c.Z,
                            c.X,
                            c.Y + Half,
                            c.Z,
                        }
                    )
                    .ToArray()
            );
            int uv = Accessor(
                "VEC2",
                2,
                m.Centres.SelectMany((_, t) => new float[] { t, 0, t, 1, t, 2 }).ToArray()
            );
            string attributes = $"\"POSITION\": {position}, \"TEXCOORD_0\": {uv}";
            if (m.Normals)
                attributes +=
                    $", \"NORMAL\": {Accessor("VEC3", 3, m.Centres.SelectMany(_ => new float[] { 0, 0, 1, 0, 0, 1, 0, 0, 1 }).ToArray())}";
            return $"{{\"attributes\": {{{attributes}}}, \"material\": {m.Material}}}";
        }
        var json = new List<string>();
        for (int i = 0; i < nodes.Length; i++)
        {
            var n = nodes[i];
            var children = Enumerable.Range(0, nodes.Length).Where(c => nodes[c].Parent == i);
            string node = $"\"name\": \"{n.Name}\", \"children\": [{string.Join(", ", children)}]";
            if (n.Transform != null)
                node += ", " + n.Transform;
            if (n.Meshes.Length > 0)
            {
                node += $", \"mesh\": {meshes.Count}";
                meshes.Add(
                    $"{{\"primitives\": [{string.Join(", ", n.Meshes.Select(Primitive))}]}}"
                );
            }
            json.Add("{" + node + "}");
        }
        return Build(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{{\"asset\": {{\"version\": \"2.0\"}}, \"nodes\": [{string.Join(", ", json)}], \"meshes\": [{string.Join(", ", meshes)}], \"materials\": [{{}}, {{}}], \"accessors\": [{string.Join(", ", accessors)}], \"bufferViews\": [{string.Join(", ", views)}], \"buffers\": [{{\"byteLength\": {bin.Count}}}]}}"
            ),
            bin.ToArray()
        );
    }
}
