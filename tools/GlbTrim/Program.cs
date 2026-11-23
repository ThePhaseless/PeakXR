using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace PeakXR.GlbTrim;

/// <summary>
/// Cuts a webxr-input-profiles GLB down to what the controller ghost draws: POSITION, NORMAL, indices and the node
/// tree. Everything off the whitelist (materials, textures, images, extensions, extras) is dropped, so the shipped
/// models stay small and carry no logos. Output is deterministic, so rerunning `mise run models` changes nothing.
/// </summary>
internal static class Program
{
    private const uint GlbMagic = 0x46546C67; // "glTF"
    private const uint JsonChunk = 0x4E4F534A; // "JSON"
    private const uint BinChunk = 0x004E4942; // "BIN\0"
    private const int FloatComponent = 5126;

    private static readonly string[] NodeKeys =
    [
        "name",
        "children",
        "mesh",
        "matrix",
        "translation",
        "rotation",
        "scale",
    ];
    private static readonly string[] SceneKeys = ["name", "nodes"];

    private static int Main(string[] args)
    {
        if (args.Length == 0 || args.Length % 3 != 0)
        {
            Console.Error.WriteLine(
                "usage: GlbTrim <in.glb> <out.glb> <source-label> [<in.glb> <out.glb> <source-label> ...]"
            );
            return 2;
        }

        for (var i = 0; i < args.Length; i += 3)
        {
            try
            {
                var trimmed = Trim(File.ReadAllBytes(args[i]), args[i + 2]);
                File.WriteAllBytes(args[i + 1], trimmed);
                Console.WriteLine($"{args[i + 1]}  {trimmed.Length} bytes");
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"GlbTrim: {args[i]}: {e.Message}");
                return 1;
            }
        }
        return 0;
    }

    private static byte[] Trim(byte[] glb, string source)
    {
        if (glb.Length < 12 || U32(glb, 0) != GlbMagic || U32(glb, 4) != 2)
        {
            throw new InvalidDataException("not a glTF 2.0 binary");
        }

        JsonObject json = null;
        var bin = ReadOnlyMemory<byte>.Empty;
        var bins = 0;
        var offset = 12;
        while (offset + 8 <= glb.Length)
        {
            var size = U32(glb, offset);
            var type = U32(glb, offset + 4);
            var start = offset + 8;
            if (size > (uint)(glb.Length - start))
            {
                throw new InvalidDataException("chunk runs past the end of the file");
            }
            if (type == JsonChunk && json == null)
            {
                json = JsonNode.Parse(glb.AsSpan(start, (int)size))?.AsObject();
            }
            else if (type == BinChunk)
            {
                if (++bins > 1)
                {
                    throw new InvalidDataException("more than one BIN chunk");
                }
                bin = glb.AsMemory(start, (int)size);
            }
            offset = start + (int)size;
        }

        if (json == null)
        {
            throw new InvalidDataException("no JSON chunk");
        }
        if (json["extensionsRequired"] != null)
        {
            throw new InvalidDataException(
                "extensionsRequired is set; the trimmed file would drop a required extension"
            );
        }

        var data = new Buffer(json, bin);
        var meshes = new JsonArray();
        foreach (var mesh in Items(json, "meshes"))
        {
            var primitives = new JsonArray();
            foreach (var primitive in Items(mesh.AsObject(), "primitives"))
            {
                var attributes = primitive["attributes"]?.AsObject();
                var outAttributes = new JsonObject();
                foreach (var name in (string[])["POSITION", "NORMAL"])
                {
                    if (attributes?[name] is { } index)
                    {
                        outAttributes[name] = data.Copy((int)index, name);
                    }
                }
                var outPrimitive = new JsonObject { ["attributes"] = outAttributes };
                if (primitive["indices"] is { } indices)
                {
                    outPrimitive["indices"] = data.Copy((int)indices, null);
                }
                if (primitive["mode"] is { } mode)
                {
                    outPrimitive["mode"] = mode.DeepClone();
                }
                primitives.Add(outPrimitive);
            }
            var outMesh = Pick(mesh.AsObject(), ["name"]);
            outMesh["primitives"] = primitives;
            meshes.Add(outMesh);
        }

        var root = new JsonObject
        {
            ["asset"] = new JsonObject
            {
                ["version"] = "2.0",
                ["generator"] = "PeakXR GlbTrim",
                ["copyright"] = "Copyright (c) 2019 Amazon, MIT (webxr-input-profiles)",
                ["extras"] = new JsonObject { ["source"] = source },
            },
        };
        if (json["scene"] is { } scene)
        {
            root["scene"] = scene.DeepClone();
        }
        root["scenes"] = PickAll(json, "scenes", SceneKeys);
        root["nodes"] = PickAll(json, "nodes", NodeKeys);
        root["meshes"] = meshes;
        root["accessors"] = data.Accessors;
        root["bufferViews"] = data.Views;
        var binOut = data.ToArray();
        root["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = binOut.Length });

        return WriteGlb(Encoding.UTF8.GetBytes(root.ToJsonString()), binOut);
    }

    private static byte[] WriteGlb(byte[] json, byte[] bin)
    {
        var jsonLength = Pad4(json.Length);
        var binLength = Pad4(bin.Length);
        var total = 12 + 8 + jsonLength + (binLength > 0 ? 8 + binLength : 0);
        var glb = new byte[total];
        BinaryPrimitives.WriteUInt32LittleEndian(glb, GlbMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(8), (uint)total);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(12), (uint)jsonLength);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(16), JsonChunk);
        json.CopyTo(glb, 20);
        glb.AsSpan(20 + json.Length, jsonLength - json.Length).Fill((byte)' ');
        if (binLength > 0)
        {
            var at = 20 + jsonLength;
            BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(at), (uint)binLength);
            BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(at + 4), BinChunk);
            bin.CopyTo(glb, at + 8);
        }
        return glb;
    }

    private static JsonArray PickAll(JsonObject json, string key, string[] keys)
    {
        var result = new JsonArray();
        foreach (var item in Items(json, key))
        {
            result.Add(Pick(item.AsObject(), keys));
        }
        return result;
    }

    private static JsonObject Pick(JsonObject source, string[] keys)
    {
        var result = new JsonObject();
        foreach (var key in keys)
        {
            if (source[key] is { } value)
            {
                result[key] = value.DeepClone();
            }
        }
        return result;
    }

    private static IEnumerable<JsonNode> Items(JsonObject json, string key) =>
        json[key]?.AsArray() ?? [];

    private static uint U32(byte[] bytes, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));

    private static int Pad4(int length) => (length + 3) & ~3;

    /// <summary>The rebuilt BIN chunk: one tightly packed, 4-byte aligned view per kept accessor.</summary>
    private sealed class Buffer(JsonObject json, ReadOnlyMemory<byte> bin)
    {
        private readonly JsonArray sourceAccessors = json["accessors"]?.AsArray() ?? [];
        private readonly JsonArray sourceViews = json["bufferViews"]?.AsArray() ?? [];
        private readonly Dictionary<int, int> copied = [];
        private readonly ArrayBufferWriter<byte> data = new();

        public JsonArray Accessors { get; } = [];
        public JsonArray Views { get; } = [];

        /// <summary>Copies accessor <paramref name="index"/> once and returns its new index; shared accessors stay shared.</summary>
        public int Copy(int index, string attribute)
        {
            if (index < 0 || index >= sourceAccessors.Count)
            {
                throw new InvalidDataException($"accessor {index} does not exist");
            }
            var accessor = sourceAccessors[index].AsObject();
            var componentType = (int)accessor["componentType"];
            if (attribute != null && componentType != FloatComponent)
            {
                throw new InvalidDataException($"{attribute} accessor {index} is not float");
            }
            if (copied.TryGetValue(index, out var done))
            {
                return done;
            }
            if (accessor["sparse"] != null)
            {
                throw new InvalidDataException($"accessor {index} is sparse");
            }
            if (accessor["bufferView"] is not { } viewIndex)
            {
                throw new InvalidDataException($"accessor {index} has no bufferView");
            }

            var type = (string)accessor["type"];
            var count = (int)accessor["count"];
            var elementSize = ComponentSize(componentType) * ComponentCount(type);
            var view = sourceViews[(int)viewIndex].AsObject();
            if ((int)view["buffer"] != 0)
            {
                throw new InvalidDataException($"accessor {index} reads an external buffer");
            }
            var stride = (int?)view["byteStride"] ?? elementSize;
            var start = ((int?)view["byteOffset"] ?? 0) + ((int?)accessor["byteOffset"] ?? 0);
            if (
                count < 0
                || (count > 0 && start + ((long)(count - 1) * stride) + elementSize > bin.Length)
            )
            {
                throw new InvalidDataException($"accessor {index} runs past the BIN chunk");
            }

            Align();
            var outOffset = data.WrittenCount;
            var source = bin.Span;
            for (var i = 0; i < count; i++)
            {
                data.Write(source.Slice(start + (i * stride), elementSize));
            }
            Views.Add(
                new JsonObject
                {
                    ["buffer"] = 0,
                    ["byteOffset"] = outOffset,
                    ["byteLength"] = count * elementSize,
                }
            );
            var result = new JsonObject
            {
                ["bufferView"] = Views.Count - 1,
                ["byteOffset"] = 0,
                ["componentType"] = componentType,
                ["count"] = count,
                ["type"] = type,
            };
            foreach (var key in (string[])["min", "max"])
            {
                if (accessor[key] is { } bound)
                {
                    result[key] = bound.DeepClone();
                }
            }
            Accessors.Add(result);
            copied[index] = Accessors.Count - 1;
            return Accessors.Count - 1;
        }

        public byte[] ToArray()
        {
            Align();
            return data.WrittenSpan.ToArray();
        }

        private void Align()
        {
            data.Write(new byte[Pad4(data.WrittenCount) - data.WrittenCount]);
        }

        private static int ComponentSize(int componentType) =>
            componentType switch
            {
                5120 or 5121 => 1,
                5122 or 5123 => 2,
                5125 or 5126 => 4,
                _ => throw new InvalidDataException($"unknown componentType {componentType}"),
            };

        // Only POSITION/NORMAL (VEC3) and indices (SCALAR) are copied; matrix types would need column padding.
        private static int ComponentCount(string type) =>
            type switch
            {
                "SCALAR" => 1,
                "VEC2" => 2,
                "VEC3" => 3,
                "VEC4" => 4,
                _ => throw new InvalidDataException($"unsupported accessor type {type}"),
            };
    }
}
