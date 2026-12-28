using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace PeakXR.Core;

/// <summary>A glTF node: name, tree links, mesh and local transform (glTF axes, row-vector matrix).</summary>
public sealed class GlbNode
{
    public string Name;
    public int Parent = -1;
    public int[] Children = Array.Empty<int>();
    public int Mesh = -1;
    public Matrix4x4 Local = Matrix4x4.Identity;
}

/// <summary>One triangle list in its node's space. <see cref="Normals"/> and <see cref="UVs"/> are null when the file
/// has none, <see cref="Material"/> is -1.</summary>
public sealed class GlbPrimitive
{
    public Vector3[] Positions;
    public Vector3[] Normals;
    public Vector2[] UVs;
    public int[] Indices;
    public int Material = -1;
}

/// <summary>A material's base colour: a linear RGB factor and the image it multiplies, -1 when there is none.</summary>
public sealed class GlbMaterial
{
    public Vector3 Color = Vector3.One;
    public int Image = -1;
}

/// <summary>What a GLB file draws: node tree, triangle meshes, base colours and images, still in glTF axes.</summary>
public sealed class GlbModel
{
    public GlbNode[] Nodes;
    public GlbPrimitive[][] Meshes;
    public int[] Roots;
    public GlbMaterial[] Materials;

    /// <summary>The image files as embedded (PNG or JPEG), views into the GLB's own bytes; empty for one that is not in
    /// the buffer.</summary>
    public ArraySegment<byte>[] Images;

    /// <summary>Index of the first node named <paramref name="name"/>, or -1.</summary>
    public int Find(string name)
    {
        for (int i = 0; i < Nodes.Length; i++)
            if (Nodes[i].Name == name)
                return i;
        return -1;
    }

    /// <summary>Node to model space: its local matrix times each ancestor's (System.Numerics row vectors).</summary>
    public Matrix4x4 World(int node)
    {
        var m = Nodes[node].Local;
        for (int p = Nodes[node].Parent; p >= 0; p = Nodes[p].Parent)
            m *= Nodes[p].Local;
        return m;
    }
}

/// <summary>
/// Reads a binary glTF (GLB v2): the shipped controller models and the runtime's render models
/// (XR_EXT_interaction_render_model hands out GLBs too). Only the subset those use is accepted (one embedded BIN
/// buffer, float positions, normals and UVs, triangle lists, base colours); anything else that the geometry needs
/// throws <see cref="FormatException"/> with the reason, so a bad file is logged and skipped instead of drawing
/// garbage.
/// </summary>
public static class Glb
{
    const uint Magic = 0x46546C67; // "glTF"
    const uint JsonChunk = 0x4E4F534A; // "JSON"
    const uint BinChunk = 0x004E4942; // "BIN\0"
    const int MaxElements = 1_000_000;
    const int Float = 5126;

    public static GlbModel Read(byte[] data)
    {
        if (data == null || data.Length < 20)
            throw Fail("file shorter than a GLB header");
        if (U32(data, 0) != Magic)
            throw Fail("not a GLB file");
        if (U32(data, 4) != 2)
            throw Fail("not GLB version 2");
        if (U32(data, 8) != (uint)data.Length)
            throw Fail("header length does not match the file");
        long jsonLength = U32(data, 12);
        if (U32(data, 16) != JsonChunk)
            throw Fail("first chunk is not JSON");
        if (20 + jsonLength > data.Length)
            throw Fail("JSON chunk runs past the end");
        var bin = new ArraySegment<byte>(data, 0, 0);
        long next = 20 + jsonLength;
        if (next + 8 <= data.Length)
        {
            long binLength = U32(data, (int)next);
            if (U32(data, (int)next + 4) != BinChunk)
                throw Fail("second chunk is not BIN");
            if (next + 8 + binLength > data.Length)
                throw Fail("BIN chunk runs past the end");
            bin = new ArraySegment<byte>(data, (int)next + 8, (int)binLength);
        }
        else if (next != data.Length)
            throw Fail("truncated chunk header");

        var root = Obj(
            MiniJson.Parse(Encoding.UTF8.GetString(data, 20, (int)jsonLength)),
            "document"
        );
        if (root.TryGetValue("extensionsRequired", out var required))
            throw Fail(
                "requires extensions " + string.Join(", ", Arr(required, "extensionsRequired"))
            );
        foreach (var buffer in List(root, "buffers"))
            if (Obj(buffer, "buffer").ContainsKey("uri"))
                throw Fail("external or data buffer uri");

        var doc = new Reader(root, bin);
        var images = doc.Images();
        var materials = Materials(root, images);
        var meshesJson = List(root, "meshes");
        var meshes = new GlbPrimitive[meshesJson.Count][];
        for (int i = 0; i < meshes.Length; i++)
            meshes[i] = doc.Mesh(Obj(meshesJson[i], "mesh"), materials.Length);
        var nodes = Nodes(List(root, "nodes"), meshes.Length);
        return new GlbModel
        {
            Nodes = nodes,
            Meshes = meshes,
            Roots = Roots(root, nodes),
            Materials = materials,
            Images = images,
        };
    }

    static GlbMaterial[] Materials(Dictionary<string, object> root, ArraySegment<byte>[] images)
    {
        var json = List(root, "materials");
        var textures = List(root, "textures");
        var materials = new GlbMaterial[json.Count];
        for (int i = 0; i < materials.Length; i++)
        {
            var material = materials[i] = new GlbMaterial();
            if (!Obj(json[i], "material").TryGetValue("pbrMetallicRoughness", out var pj))
                continue;
            var pbr = Obj(pj, "pbrMetallicRoughness");
            if (pbr.TryGetValue("baseColorFactor", out var fj))
            {
                var f = Floats(fj, 4, "baseColorFactor");
                material.Color = new Vector3(f[0], f[1], f[2]);
            }
            if (!pbr.TryGetValue("baseColorTexture", out var bj))
                continue;
            var slot = Obj(bj, "baseColorTexture");
            var texture = Obj(
                textures[Int(Get(slot, "index"), "texture index", textures.Count - 1)],
                "texture"
            );
            // Only TEXCOORD_0 is read, and a texture may leave its source to an extension.
            if (Long(slot, "texCoord") != 0 || !texture.TryGetValue("source", out var source))
                continue;
            int image = Int(source, "texture source", images.Length - 1);
            if (images[image].Count > 0)
                material.Image = image;
        }
        return materials;
    }

    static GlbNode[] Nodes(List<object> json, int meshCount)
    {
        var nodes = new GlbNode[json.Count];
        for (int i = 0; i < nodes.Length; i++)
            nodes[i] = Node(Obj(json[i], "node"), nodes.Length, meshCount);
        for (int i = 0; i < nodes.Length; i++)
        {
            foreach (int c in nodes[i].Children)
            {
                if (nodes[c].Parent >= 0)
                    throw Fail("node " + c + " has two parents");
                nodes[c].Parent = i;
            }
        }
        // Every node has at most one parent now, so any node a root cannot reach sits in (or under) a cycle.
        var stack = new Stack<int>();
        int reached = 0;
        for (int i = 0; i < nodes.Length; i++)
            if (nodes[i].Parent < 0)
                stack.Push(i);
        while (stack.Count > 0)
        {
            reached++;
            foreach (int c in nodes[stack.Pop()].Children)
                stack.Push(c);
        }
        if (reached != nodes.Length)
            throw Fail("node hierarchy has a cycle");
        return nodes;
    }

    static GlbNode Node(Dictionary<string, object> json, int nodeCount, int meshCount)
    {
        var node = new GlbNode();
        if (json.TryGetValue("name", out var name) && name != null)
            node.Name = name as string ?? throw Fail("node name is not a string");
        if (json.TryGetValue("mesh", out var mesh))
            node.Mesh = Int(mesh, "node mesh", meshCount - 1);
        var children = List(json, "children");
        node.Children = new int[children.Count];
        for (int i = 0; i < children.Count; i++)
            node.Children[i] = Int(children[i], "node child", nodeCount - 1);
        if (json.TryGetValue("matrix", out var matrix))
        {
            var m = Floats(matrix, 16, "node matrix");
            // glTF stores column vectors column by column, which is this row-vector matrix row by row.
            node.Local = new Matrix4x4(
                m[0],
                m[1],
                m[2],
                m[3],
                m[4],
                m[5],
                m[6],
                m[7],
                m[8],
                m[9],
                m[10],
                m[11],
                m[12],
                m[13],
                m[14],
                m[15]
            );
            return node;
        }
        var t = json.TryGetValue("translation", out var tj)
            ? Floats(tj, 3, "node translation")
            : new[] { 0f, 0f, 0f };
        var r = json.TryGetValue("rotation", out var rj)
            ? Floats(rj, 4, "node rotation")
            : new[] { 0f, 0f, 0f, 1f };
        var s = json.TryGetValue("scale", out var sj)
            ? Floats(sj, 3, "node scale")
            : new[] { 1f, 1f, 1f };
        node.Local =
            Matrix4x4.CreateScale(s[0], s[1], s[2])
            * Matrix4x4.CreateFromQuaternion(new Quaternion(r[0], r[1], r[2], r[3]))
            * Matrix4x4.CreateTranslation(t[0], t[1], t[2]);
        return node;
    }

    static int[] Roots(Dictionary<string, object> root, GlbNode[] nodes)
    {
        var scenes = List(root, "scenes");
        if (scenes.Count > 0)
        {
            int scene = root.TryGetValue("scene", out var sj)
                ? Int(sj, "scene", scenes.Count - 1)
                : 0;
            var list = List(Obj(scenes[scene], "scene"), "nodes");
            var roots = new int[list.Count];
            for (int i = 0; i < roots.Length; i++)
                roots[i] = Int(list[i], "scene node", nodes.Length - 1);
            return roots;
        }
        var parentless = new List<int>();
        for (int i = 0; i < nodes.Length; i++)
            if (nodes[i].Parent < 0)
                parentless.Add(i);
        return parentless.ToArray();
    }

    /// <summary>Accessor and buffer-view lookups into the one BIN buffer.</summary>
    sealed class Reader(Dictionary<string, object> root, ArraySegment<byte> bin)
    {
        readonly List<object> accessors = List(root, "accessors");
        readonly List<object> views = List(root, "bufferViews");

        public ArraySegment<byte>[] Images()
        {
            var json = List(root, "images");
            var images = new ArraySegment<byte>[json.Count];
            for (int i = 0; i < images.Length; i++)
            {
                var image = Obj(json[i], "image");
                if (image.ContainsKey("uri"))
                {
                    images[i] = ArraySegment<byte>.Empty;
                    continue;
                }
                var (_, offset, length) = Region(Get(image, "bufferView"), "image");
                images[i] = new ArraySegment<byte>(bin.Array, offset, length);
            }
            return images;
        }

        public GlbPrimitive[] Mesh(Dictionary<string, object> mesh, int materialCount)
        {
            var prims = List(mesh, "primitives");
            var result = new GlbPrimitive[prims.Count];
            for (int i = 0; i < result.Length; i++)
                result[i] = Primitive(Obj(prims[i], "primitive"), materialCount);
            return result;
        }

        GlbPrimitive Primitive(Dictionary<string, object> prim, int materialCount)
        {
            if (prim.TryGetValue("mode", out var mode) && Int(mode, "primitive mode", 6) != 4)
                throw Fail("primitive is not a triangle list");
            var attributes = Obj(Get(prim, "attributes"), "attributes");
            var positions = Vec3(Get(attributes, "POSITION"), "POSITION");
            Vector3[] normals = null;
            if (attributes.TryGetValue("NORMAL", out var n))
            {
                normals = Vec3(n, "NORMAL");
                if (normals.Length != positions.Length)
                    throw Fail("NORMAL count differs from POSITION");
            }
            Vector2[] uvs = null;
            if (attributes.TryGetValue("TEXCOORD_0", out var uv))
            {
                uvs = Vec2(uv, "TEXCOORD_0");
                if (uvs.Length != positions.Length)
                    throw Fail("TEXCOORD_0 count differs from POSITION");
            }
            int[] indices;
            if (prim.TryGetValue("indices", out var ij))
                indices = Indices(ij, positions.Length);
            else
            {
                indices = new int[positions.Length];
                for (int i = 0; i < indices.Length; i++)
                    indices[i] = i;
            }
            if (indices.Length % 3 != 0)
                throw Fail("triangle list length is not a multiple of 3");
            return new GlbPrimitive
            {
                Positions = positions,
                Normals = normals,
                UVs = uvs,
                Indices = indices,
                Material = prim.TryGetValue("material", out var material)
                    ? Int(material, "primitive material", materialCount - 1)
                    : -1,
            };
        }

        Vector3[] Vec3(object accessor, string what)
        {
            var (offset, stride, count) = FloatView(accessor, what, "VEC3", 3);
            var a = bin.Array;
            var v = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                int at = offset + i * stride;
                v[i] = new Vector3(
                    BitConverter.ToSingle(a, at),
                    BitConverter.ToSingle(a, at + 4),
                    BitConverter.ToSingle(a, at + 8)
                );
            }
            return v;
        }

        Vector2[] Vec2(object accessor, string what)
        {
            var (offset, stride, count) = FloatView(accessor, what, "VEC2", 2);
            var a = bin.Array;
            var v = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                int at = offset + i * stride;
                v[i] = new Vector2(BitConverter.ToSingle(a, at), BitConverter.ToSingle(a, at + 4));
            }
            return v;
        }

        (int offset, int stride, int count) FloatView(
            object accessor,
            string what,
            string type,
            int components
        )
        {
            var view = View(accessor, what, type, components, out int component);
            return component == Float ? view : throw Fail(what + " is not float");
        }

        int[] Indices(object accessor, int vertexCount)
        {
            var (offset, stride, count) = View(accessor, "indices", "SCALAR", 1, out int component);
            var a = bin.Array;
            var v = new int[count];
            for (int i = 0; i < count; i++)
            {
                int at = offset + i * stride;
                long index = component switch
                {
                    5121 => a[at],
                    5123 => BitConverter.ToUInt16(a, at),
                    5125 => BitConverter.ToUInt32(a, at),
                    _ => throw Fail("indices are not unsigned 8, 16 or 32 bit"),
                };
                if (index >= vertexCount)
                    throw Fail("index " + index + " past the vertex count " + vertexCount);
                v[i] = (int)index;
            }
            return v;
        }

        /// <summary>Absolute byte offset, stride and count of an accessor, bounds-checked against its view and the
        /// buffer.</summary>
        (int offset, int stride, int count) View(
            object index,
            string what,
            string type,
            int components,
            out int component
        )
        {
            var acc = Obj(Pick(accessors, index, what), what);
            if (acc.ContainsKey("sparse"))
                throw Fail(what + " uses a sparse accessor");
            if (!acc.TryGetValue("bufferView", out var viewIndex))
                throw Fail(what + " has no bufferView");
            if (Get(acc, "type") as string != type)
                throw Fail(what + " is not " + type);
            component = Int(Get(acc, "componentType"), what + " componentType", int.MaxValue);
            int size = component switch
            {
                5120 or 5121 => 1,
                5122 or 5123 => 2,
                5125 or Float => 4,
                _ => throw Fail(what + " has an unknown componentType"),
            };
            int count = Int(Get(acc, "count"), what + " count", int.MaxValue);
            if (count > MaxElements)
                throw Fail(what + " has more than " + MaxElements + " elements");
            var (view, viewOffset, viewLength) = Region(viewIndex, what);
            long elem = (long)size * components;
            long stride = Long(view, "byteStride");
            if (stride == 0)
                stride = elem;
            else if (stride < elem)
                throw Fail(what + " byteStride is shorter than an element");
            long offset = Long(acc, "byteOffset");
            if (count > 0 && offset + stride * (count - 1) + elem > viewLength)
                throw Fail(what + " runs past its bufferView");
            return ((int)(viewOffset + offset), (int)stride, count);
        }

        /// <summary>A buffer view with its absolute byte offset and length, bounds-checked against the
        /// buffer.</summary>
        (Dictionary<string, object> view, int offset, int length) Region(object index, string what)
        {
            var view = Obj(Pick(views, index, what + " bufferView"), "bufferView");
            if (
                view.TryGetValue("buffer", out var buffer)
                && Int(buffer, "buffer", int.MaxValue) != 0
            )
                throw Fail(what + " is not in the embedded buffer");
            long offset = Long(view, "byteOffset");
            int length = Int(Get(view, "byteLength"), "byteLength", int.MaxValue);
            if (offset + length > bin.Count)
                throw Fail(what + " bufferView runs past the buffer");
            return (view, (int)(bin.Offset + offset), length);
        }

        static object Pick(List<object> list, object index, string what) =>
            list[Int(index, what, list.Count - 1)];
    }

    static FormatException Fail(string reason) => new("GLB: " + reason);

    static uint U32(byte[] data, int at) => BitConverter.ToUInt32(data, at);

    static object Get(Dictionary<string, object> o, string key) =>
        o.TryGetValue(key, out var v) ? v : throw Fail("missing " + key);

    static Dictionary<string, object> Obj(object o, string what) =>
        o as Dictionary<string, object> ?? throw Fail(what + " is not an object");

    static List<object> Arr(object o, string what) =>
        o as List<object> ?? throw Fail(what + " is not an array");

    /// <summary>An optional array member; empty when absent.</summary>
    static List<object> List(Dictionary<string, object> o, string key) =>
        o.TryGetValue(key, out var v) ? Arr(v, key) : new List<object>();

    /// <summary>An optional non-negative integer member; 0 when absent.</summary>
    static long Long(Dictionary<string, object> o, string key) =>
        o.TryGetValue(key, out var v) ? Int(v, key, int.MaxValue) : 0;

    /// <summary>A whole number in 0..<paramref name="max"/>.</summary>
    static int Int(object o, string what, int max)
    {
        if (o is not double d || d != Math.Floor(d) || d < 0 || d > max)
            throw Fail(what + " is not an index in range");
        return (int)d;
    }

    static float[] Floats(object o, int count, string what)
    {
        var list = Arr(o, what);
        if (list.Count != count)
            throw Fail(what + " needs " + count + " numbers");
        var f = new float[count];
        for (int i = 0; i < count; i++)
            f[i] = list[i] is double d ? (float)d : throw Fail(what + " is not numeric");
        return f;
    }
}
