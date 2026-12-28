using System.Linq;

namespace PeakXR.Core.Tests;

public class GlbTests
{
    // Triangle (0,0,0), (1,0,0), (0,1,0), then u16 indices 0, 1, 2.
    static readonly byte[] TriBin = GlbBuilder.Bin(
        0f,
        0f,
        0f,
        1f,
        0f,
        0f,
        0f,
        1f,
        0f,
        (ushort)0,
        (ushort)1,
        (ushort)2
    );

    const string TriAccessors = """
        "accessors": [
          {"bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3"},
          {"bufferView": 1, "componentType": 5123, "count": 3, "type": "SCALAR"}
        ],
        "bufferViews": [
          {"buffer": 0, "byteOffset": 0, "byteLength": 36},
          {"buffer": 0, "byteOffset": 36, "byteLength": 6}
        ],
        "buffers": [{"byteLength": 42}]
        """;

    const string TriMesh = """
        "meshes": [{"primitives": [{"attributes": {"POSITION": 0}, "indices": 1, "mode": 4}]}]
        """;

    static string Doc(string nodes, string accessors = TriAccessors, string extra = "") =>
        "{\"asset\": {\"version\": \"2.0\"}, "
        + extra
        + nodes
        + ", "
        + TriMesh
        + ", "
        + accessors
        + "}";

    static GlbModel Tri(string nodes = "\"nodes\": [{\"name\": \"tri\", \"mesh\": 0}]") =>
        Glb.Read(GlbBuilder.Build(Doc(nodes), TriBin));

    static void Bad(string json, byte[] bin) =>
        Assert.Throws<FormatException>(() => Glb.Read(GlbBuilder.Build(json, bin)));

    [Fact]
    public void Read_SingleTriangle()
    {
        var m = Tri();
        Assert.Single(m.Nodes);
        Assert.Equal("tri", m.Nodes[0].Name);
        Assert.Equal(-1, m.Nodes[0].Parent);
        Assert.Empty(m.Nodes[0].Children);
        Assert.Equal(0, m.Nodes[0].Mesh);
        Assert.Equal(new[] { 0 }, m.Roots);
        Assert.Equal(0, m.Find("tri"));
        Assert.Equal(-1, m.Find("missing"));
        var p = Assert.Single(m.Meshes[0]);
        Assert.Equal(new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY }, p.Positions);
        Assert.Null(p.Normals);
        Assert.Equal(new[] { 0, 1, 2 }, p.Indices);
        Assert.Equal(Matrix4x4.Identity, m.World(0));
    }

    [Fact]
    public void Read_ParentTranslationAndChildTrs_GiveWorldPositions()
    {
        // Parent: 90 degrees about Z, then (1,2,3). Child: scale 2, 90 degrees about Y, then (1,0,0).
        var m = Tri(
            """
            "scene": 0, "scenes": [{"nodes": [0]}],
            "nodes": [
              {"name": "parent", "children": [1], "translation": [1, 2, 3], "rotation": [0, 0, 0.70710678, 0.70710678]},
              {"name": "child", "mesh": 0, "translation": [1, 0, 0], "rotation": [0, 0.70710678, 0, 0.70710678], "scale": [2, 2, 2]}
            ]
            """
        );
        Assert.Equal(0, m.Nodes[1].Parent);
        Assert.Equal(new[] { 1 }, m.Nodes[0].Children);
        // (1,0,0) -> scale (2,0,0) -> about Y (0,0,-2) -> +(1,0,0) (1,0,-2) -> about Z (0,1,-2) -> +(1,2,3).
        TestUtil.Near(new Vector3(1f, 3f, 1f), Vector3.Transform(Vector3.UnitX, m.World(1)));
        TestUtil.Near(new Vector3(1f, 2f, 3f), Vector3.Transform(Vector3.Zero, m.World(0)));
    }

    [Fact]
    public void Read_MatrixNode_IsColumnMajor()
    {
        // 90 degrees about Z, translation (5,6,7), glTF column-major.
        var m = Tri(
            """
            "nodes": [{"mesh": 0, "matrix": [0, 1, 0, 0, -1, 0, 0, 0, 0, 0, 1, 0, 5, 6, 7, 1]}]
            """
        );
        Assert.Null(m.Nodes[0].Name);
        TestUtil.Near(new Vector3(5f, 7f, 7f), Vector3.Transform(Vector3.UnitX, m.World(0)));
    }

    [Fact]
    public void Read_RootsFallBackToParentlessNodes()
    {
        var m = Tri(
            """
            "nodes": [{"children": [2]}, {"mesh": 0}, {"mesh": 0}]
            """
        );
        Assert.Equal(new[] { 0, 1 }, m.Roots);
        Assert.Equal(0, m.Nodes[2].Parent);
    }

    [Theory]
    [InlineData(5121)]
    [InlineData(5123)]
    [InlineData(5125)]
    public void Read_IndexComponentTypes(int componentType)
    {
        int size =
            componentType == 5121 ? 1
            : componentType == 5123 ? 2
            : 4;
        var positions = GlbBuilder.Bin(0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f);
        var bin = new byte[36 + 3 * size];
        Array.Copy(positions, bin, 36);
        int[] idx = { 2, 1, 0 };
        for (int i = 0; i < 3; i++)
            bin[36 + i * size] = (byte)idx[i];
        string accessors = $$"""
            "accessors": [
              {"bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3"},
              {"bufferView": 1, "componentType": {{componentType}}, "count": 3, "type": "SCALAR"}
            ],
            "bufferViews": [
              {"buffer": 0, "byteLength": 36},
              {"buffer": 0, "byteOffset": 36, "byteLength": {{3 * size}}}
            ],
            "buffers": [{"byteLength": {{bin.Length}}}]
            """;
        var m = Glb.Read(GlbBuilder.Build(Doc("\"nodes\": [{\"mesh\": 0}]", accessors), bin));
        Assert.Equal(new[] { 2, 1, 0 }, m.Meshes[0][0].Indices);
    }

    [Fact]
    public void Read_NoIndices_AreSequential()
    {
        string json = """
            {"asset": {"version": "2.0"}, "nodes": [{"mesh": 0}],
             "meshes": [{"primitives": [{"attributes": {"POSITION": 0}}]}],
             "accessors": [{"bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3"}],
             "bufferViews": [{"buffer": 0, "byteLength": 36}],
             "buffers": [{"byteLength": 36}]}
            """;
        var m = Glb.Read(GlbBuilder.Build(json, TriBin));
        Assert.Equal(new[] { 0, 1, 2 }, m.Meshes[0][0].Indices);
    }

    [Fact]
    public void Read_InterleavedByteStride()
    {
        // Each vertex: position then normal, 24 bytes.
        var bin = GlbBuilder.Bin(
            0f,
            0f,
            0f,
            0f,
            0f,
            1f,
            1f,
            0f,
            0f,
            0f,
            1f,
            0f,
            0f,
            1f,
            0f,
            1f,
            0f,
            0f
        );
        string json = """
            {"asset": {"version": "2.0"}, "nodes": [{"mesh": 0}],
             "meshes": [{"primitives": [{"attributes": {"POSITION": 0, "NORMAL": 1}}]}],
             "accessors": [
               {"bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3"},
               {"bufferView": 0, "byteOffset": 12, "componentType": 5126, "count": 3, "type": "VEC3"}
             ],
             "bufferViews": [{"buffer": 0, "byteLength": 72, "byteStride": 24}],
             "buffers": [{"byteLength": 72}]}
            """;
        var p = Glb.Read(GlbBuilder.Build(json, bin)).Meshes[0][0];
        Assert.Equal(new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY }, p.Positions);
        Assert.Equal(new[] { Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX }, p.Normals);
    }

    [Fact]
    public void Read_BadMagic_Throws()
    {
        var data = GlbBuilder.Build(Doc("\"nodes\": [{\"mesh\": 0}]"), TriBin);
        data[0] = (byte)'x';
        Assert.Throws<FormatException>(() => Glb.Read(data));
    }

    [Fact]
    public void Read_BadVersion_Throws()
    {
        var data = GlbBuilder.Build(Doc("\"nodes\": [{\"mesh\": 0}]"), TriBin);
        data[4] = 1;
        Assert.Throws<FormatException>(() => Glb.Read(data));
    }

    [Fact]
    public void Read_TruncatedChunk_Throws()
    {
        var data = GlbBuilder.Build(Doc("\"nodes\": [{\"mesh\": 0}]"), TriBin);
        Assert.Throws<FormatException>(() => Glb.Read(data.AsSpan(0, data.Length - 4).ToArray()));
        Assert.Throws<FormatException>(() => Glb.Read(new byte[8]));
        // Header length kept, BIN chunk claims more than the file holds.
        var lying = (byte[])data.Clone();
        int binHeader = 20 + BitConverter.ToInt32(lying, 12);
        BitConverter.GetBytes(4096).CopyTo(lying, binHeader);
        Assert.Throws<FormatException>(() => Glb.Read(lying));
    }

    [Fact]
    public void Read_AccessorPastItsView_Throws()
    {
        Bad(
            Doc(
                "\"nodes\": [{\"mesh\": 0}]",
                TriAccessors.Replace(
                    "\"count\": 3, \"type\": \"VEC3\"",
                    "\"count\": 4, \"type\": \"VEC3\"",
                    StringComparison.Ordinal
                )
            ),
            TriBin
        );
    }

    [Fact]
    public void Read_ViewPastTheBuffer_Throws()
    {
        Bad(
            Doc(
                "\"nodes\": [{\"mesh\": 0}]",
                TriAccessors.Replace(
                    "\"byteOffset\": 36, \"byteLength\": 6",
                    "\"byteOffset\": 4000000000, \"byteLength\": 6",
                    StringComparison.Ordinal
                )
            ),
            TriBin
        );
    }

    [Fact]
    public void Read_IndexOutOfRange_Throws()
    {
        var bin = (byte[])TriBin.Clone();
        bin[40] = 3;
        Bad(Doc("\"nodes\": [{\"mesh\": 0}]"), bin);
    }

    [Fact]
    public void Read_ExternalUri_Throws()
    {
        Bad(
            Doc(
                "\"nodes\": [{\"mesh\": 0}]",
                TriAccessors.Replace(
                    "{\"byteLength\": 42}",
                    "{\"byteLength\": 42, \"uri\": \"data.bin\"}",
                    StringComparison.Ordinal
                )
            ),
            TriBin
        );
    }

    [Fact]
    public void Read_ExtensionsRequired_Throws()
    {
        Bad(
            Doc(
                "\"nodes\": [{\"mesh\": 0}]",
                extra: "\"extensionsRequired\": [\"KHR_draco_mesh_compression\"], "
            ),
            TriBin
        );
    }

    [Fact]
    public void Read_SparseAccessor_Throws()
    {
        Bad(
            Doc(
                "\"nodes\": [{\"mesh\": 0}]",
                TriAccessors.Replace(
                    "\"count\": 3, \"type\": \"VEC3\"",
                    "\"count\": 3, \"type\": \"VEC3\", \"sparse\": {}",
                    StringComparison.Ordinal
                )
            ),
            TriBin
        );
    }

    [Fact]
    public void Read_QuantizedPosition_Throws()
    {
        Bad(
            Doc(
                "\"nodes\": [{\"mesh\": 0}]",
                TriAccessors.Replace(
                    "\"componentType\": 5126",
                    "\"componentType\": 5123",
                    StringComparison.Ordinal
                )
            ),
            TriBin
        );
    }

    [Fact]
    public void Read_TooManyElements_Throws()
    {
        Bad(
            Doc(
                "\"nodes\": [{\"mesh\": 0}]",
                TriAccessors.Replace(
                    "\"count\": 3, \"type\": \"SCALAR\"",
                    "\"count\": 1000001, \"type\": \"SCALAR\"",
                    StringComparison.Ordinal
                )
            ),
            TriBin
        );
    }

    [Fact]
    public void Read_NodeWithTwoParents_Throws()
    {
        Bad(Doc("\"nodes\": [{\"children\": [2]}, {\"children\": [2]}, {\"mesh\": 0}]"), TriBin);
    }

    [Fact]
    public void Read_Cycle_Throws()
    {
        Bad(Doc("\"nodes\": [{\"mesh\": 0}, {\"children\": [2]}, {\"children\": [1]}]"), TriBin);
    }

    [Theory]
    [InlineData("\"nodes\": 5")]
    [InlineData("\"nodes\": [{\"mesh\": -1}]")]
    [InlineData("\"nodes\": [{\"mesh\": 1.5}]")]
    [InlineData("\"nodes\": [{\"mesh\": 7}]")]
    [InlineData("\"nodes\": [{\"children\": [9]}]")]
    [InlineData("\"nodes\": [{\"name\": 3}]")]
    [InlineData("\"nodes\": [{\"matrix\": [1, 2]}]")]
    [InlineData("\"nodes\": [{\"mesh\": 1e300}]")]
    public void Read_WrongShapedJson_Throws(string nodes)
    {
        Bad(Doc(nodes), TriBin);
    }

    [Fact]
    public void Read_NonTriangleMode_Throws()
    {
        Bad(
            Doc("\"nodes\": [{\"mesh\": 0}]")
                .Replace("\"mode\": 4", "\"mode\": 1", StringComparison.Ordinal),
            TriBin
        );
    }

    static readonly byte[] ImageBytes = { 0x89, 0x50, 0x4E, 0x47, 7 };

    // The triangle's positions, three UVs, then the image as the last bytes of the buffer.
    static readonly byte[] TexturedBin = GlbBuilder.Bin(
        0f,
        0f,
        0f,
        1f,
        0f,
        0f,
        0f,
        1f,
        0f,
        0.25f,
        0.5f,
        -17f,
        4.25f,
        1f,
        0f,
        ImageBytes
    );

    // Textures 0 and 1 are swapped against the images, so a skipped step of the chain shows.
    const string TexturedJson = """
        {"asset": {"version": "2.0"}, "nodes": [{"mesh": 0}],
         "meshes": [{"primitives": [{"attributes": {"POSITION": 0, "TEXCOORD_0": 1}, "material": 1}]}],
         "materials": [
           {},
           {"pbrMetallicRoughness": {
             "baseColorFactor": [0.5, 0.25, 0.75, 1], "baseColorTexture": {"index": 0}}},
           {"pbrMetallicRoughness": {"baseColorTexture": {"index": 1}}},
           {"pbrMetallicRoughness": {"baseColorTexture": {"index": 0, "texCoord": 1}}},
           {"pbrMetallicRoughness": {"baseColorFactor": [0, 0, 1, 1]}},
           {"pbrMetallicRoughness": {"baseColorTexture": {"index": 2}}}
         ],
         "textures": [{"source": 1}, {"source": 0}, {}],
         "images": [{"uri": "data:image/png;base64,AAAA"}, {"bufferView": 2, "mimeType": "image/png"}],
         "accessors": [
           {"bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3"},
           {"bufferView": 1, "componentType": 5126, "count": 3, "type": "VEC2"}
         ],
         "bufferViews": [
           {"buffer": 0, "byteLength": 36},
           {"buffer": 0, "byteOffset": 36, "byteLength": 24},
           {"buffer": 0, "byteOffset": 60, "byteLength": 5}
         ],
         "buffers": [{"byteLength": 65}]}
        """;

    static GlbModel Textured() => Glb.Read(GlbBuilder.Build(TexturedJson, TexturedBin));

    [Fact]
    public void Read_Uvs()
    {
        var p = Textured().Meshes[0][0];
        Assert.Equal(
            new[] { new Vector2(0.25f, 0.5f), new Vector2(-17f, 4.25f), new Vector2(1f, 0f) },
            p.UVs
        );
        Assert.Equal(1, p.Material);
    }

    [Fact]
    public void Read_Materials_FollowTextureToImage()
    {
        var m = Textured();
        Assert.Equal(new[] { -1, 1, -1, -1, -1, -1 }, m.Materials.Select(x => x.Image));
        Assert.Equal(Vector3.One, m.Materials[0].Color);
        Assert.Equal(new Vector3(0.5f, 0.25f, 0.75f), m.Materials[1].Color);
        Assert.Equal(Vector3.One, m.Materials[2].Color);
        Assert.Equal(Vector3.UnitZ, m.Materials[4].Color);
    }

    [Fact]
    public void Read_Images_AreTheEmbeddedBytes()
    {
        var m = Textured();
        Assert.Equal(2, m.Images.Length);
        Assert.Equal(0, m.Images[0].Count);
        Assert.Equal(ImageBytes, m.Images[1].ToArray());
    }

    [Fact]
    public void Read_NoUvsOrMaterials()
    {
        var m = Tri();
        Assert.Null(m.Meshes[0][0].UVs);
        Assert.Equal(-1, m.Meshes[0][0].Material);
        Assert.Empty(m.Materials);
        Assert.Empty(m.Images);
    }

    [Theory]
    // UV count, component type and shape.
    [InlineData("\"count\": 3, \"type\": \"VEC2\"", "\"count\": 2, \"type\": \"VEC2\"")]
    [InlineData("5126, \"count\": 3, \"type\": \"VEC2\"", "5123, \"count\": 3, \"type\": \"VEC2\"")]
    [InlineData("\"TEXCOORD_0\": 1", "\"TEXCOORD_0\": 0")]
    // Image view past the buffer, or in another one.
    [InlineData("\"byteOffset\": 60, \"byteLength\": 5", "\"byteOffset\": 60, \"byteLength\": 9")]
    [InlineData("\"buffer\": 0, \"byteOffset\": 60", "\"buffer\": 1, \"byteOffset\": 60")]
    // Links to things that are not there.
    [InlineData("\"material\": 1", "\"material\": 6")]
    [InlineData("\"baseColorTexture\": {\"index\": 2}", "\"baseColorTexture\": {\"index\": 3}")]
    [InlineData("\"source\": 1", "\"source\": 2")]
    [InlineData("\"bufferView\": 2", "\"bufferView\": 3")]
    [InlineData("\"bufferView\": 2, ", "")]
    [InlineData("[0, 0, 1, 1]", "[0, 0, 1]")]
    public void Read_BrokenTextureData_Throws(string good, string bad)
    {
        string json = TexturedJson.Replace(good, bad, StringComparison.Ordinal);
        Assert.NotEqual(TexturedJson, json);
        Bad(json, TexturedBin);
    }
}
