using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace PeakXR.Core.Tests;

public class PngPixelsTests
{
    const int Grey = 0;
    const int Rgb = 2;
    const int Palette = 3;
    const int Rgba = 6;

    /// <summary>Rows without a filter: each gets a 0 byte in front.</summary>
    static byte[] Rows(int stride, params byte[] pixels) =>
        pixels.Chunk(stride).SelectMany(row => row.Prepend((byte)0)).ToArray();

    static byte[] Zlib(byte[] scan)
    {
        using var packed = new MemoryStream();
        packed.Write([0x78, 0x9C]);
        using (var deflate = new DeflateStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(scan);
        packed.Write(new byte[4]); // Adler-32, which the reader does not check
        return packed.ToArray();
    }

    static byte[] Header(int width, int height, int type, int depth = 8, int interlace = 0)
    {
        var h = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(h, width);
        BinaryPrimitives.WriteInt32BigEndian(h.AsSpan(4), height);
        h[8] = (byte)depth;
        h[9] = (byte)type;
        h[12] = (byte)interlace;
        return h;
    }

    static byte[] File(params (string Name, byte[] Data)[] chunks)
    {
        var file = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var length = new byte[4];
        foreach (var (name, data) in chunks)
        {
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            file.AddRange(length);
            file.AddRange(Encoding.ASCII.GetBytes(name));
            file.AddRange(data);
            file.AddRange(new byte[4]); // CRC, which the reader does not check
        }
        return file.ToArray();
    }

    static byte[] Png(int width, int height, int type, byte[] scan) =>
        File(("IHDR", Header(width, height, type)), ("IDAT", Zlib(scan)), ("IEND", []));

    static byte[] Read(byte[] png, int maxSize = 4096) =>
        PngPixels.Read(png, maxSize, out _, out _);

    static void Refused(string reason, byte[] png) =>
        Assert.Contains(
            reason,
            Assert.Throws<FormatException>(() => Read(png)).Message,
            StringComparison.Ordinal
        );

    [Fact]
    public void Rgba_IsReadAsItIs_FirstRowOnTop()
    {
        byte[] pixels =
        [
            1,
            2,
            3,
            4,
            5,
            6,
            7,
            8,
            9,
            10,
            11,
            12,
            13,
            14,
            15,
            16,
            17,
            18,
            19,
            20,
            21,
            22,
            23,
            24,
        ];
        var read = PngPixels.Read(Png(2, 3, Rgba, Rows(8, pixels)), 4096, out int w, out int h);
        Assert.Equal((2, 3), (w, h));
        Assert.Equal(pixels, read);
    }

    [Fact]
    public void Rgb_And_Grey_AreOpaque()
    {
        Assert.Equal([1, 2, 3, 255, 4, 5, 6, 255], Read(Png(2, 1, Rgb, Rows(6, 1, 2, 3, 4, 5, 6))));
        Assert.Equal([7, 7, 7, 255, 9, 9, 9, 255], Read(Png(2, 1, Grey, Rows(2, 7, 9))));
    }

    [Fact]
    public void Palette_TakesItsColours_AndTheAlphaItHas()
    {
        var header = ("IHDR", Header(2, 1, Palette));
        var colours = ("PLTE", new byte[] { 1, 2, 3, 4, 5, 6 });
        var data = ("IDAT", Zlib(Rows(2, 1, 0)));
        Assert.Equal([4, 5, 6, 255, 1, 2, 3, 255], Read(File(header, colours, data, ("IEND", []))));
        // tRNS may be shorter than the palette: the rest is opaque.
        Assert.Equal(
            [4, 5, 6, 255, 1, 2, 3, 40],
            Read(File(header, colours, ("tRNS", [40]), data, ("IEND", [])))
        );
    }

    [Fact]
    public void BadPalettes_AreRefused()
    {
        var header = ("IHDR", Header(1, 1, Palette));
        var data = ("IDAT", Zlib(Rows(1, 2)));
        Refused("PLTE", File(header, data, ("IEND", [])));
        Refused("PLTE", File(header, ("PLTE", new byte[4]), data, ("IEND", [])));
        Refused("PLTE", File(header, ("PLTE", new byte[771]), data, ("IEND", [])));
        Refused("past the palette", File(header, ("PLTE", new byte[6]), data, ("IEND", [])));
    }

    [Theory]
    [InlineData(Grey, 1)]
    [InlineData(Rgb, 3)]
    [InlineData(Rgba, 4)]
    public void EveryFilter_IsUndone_AlsoOnTheFirstRow(int type, int size)
    {
        const int width = 7;
        const int height = 10;
        int stride = width * size;
        var raw = new byte[stride * height];
        new Random(5).NextBytes(raw);
        byte At(int y, int x) => y < 0 || x < 0 ? (byte)0 : raw[y * stride + x];
        for (int first = 0; first < 5; first++)
        {
            var scan = new List<byte>();
            for (int y = 0; y < height; y++)
            {
                int filter = (first + y) % 5;
                scan.Add((byte)filter);
                for (int x = 0; x < stride; x++)
                {
                    int left = At(y, x - size);
                    int up = At(y - 1, x);
                    int corner = x < size ? 0 : At(y - 1, x - size);
                    int guess = filter switch
                    {
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        // The spec's predictor: the nearest to left + up - corner, ties in this order.
                        4 => new[] { left, up, corner }.MinBy(v =>
                            Math.Abs(left + up - corner - v)
                        ),
                        _ => 0,
                    };
                    scan.Add((byte)(At(y, x) - guess));
                }
            }
            Assert.Equal(
                Read(Png(width, height, type, Rows(stride, raw))),
                Read(Png(width, height, type, scan.ToArray()))
            );
        }
    }

    [Fact]
    public void ImageData_MaySpreadOverSeveralChunks()
    {
        var packed = Zlib(Rows(4, 1, 2, 3, 4));
        var split = File(
            ("IHDR", Header(1, 1, Rgba)),
            ("IDAT", packed[..1]),
            ("IDAT", []),
            ("IDAT", packed[1..5]),
            ("IDAT", packed[5..]),
            ("IEND", [])
        );
        Assert.Equal([1, 2, 3, 4], Read(split));
    }

    [Fact]
    public void Reading_StopsAtIend_AndStaysInsideTheSegment()
    {
        var png = Png(1, 1, Rgba, Rows(4, 1, 2, 3, 4));
        Assert.Equal([1, 2, 3, 4], Read([.. png, 0, 0]));

        byte[] buffer = [9, 9, 9, .. png, 9];
        Assert.Equal(
            [1, 2, 3, 4],
            PngPixels.Read(new ArraySegment<byte>(buffer, 3, png.Length), 4096, out _, out _)
        );
        Assert.Throws<FormatException>(() =>
            PngPixels.Read(new ArraySegment<byte>(buffer, 3, png.Length - 1), 4096, out _, out _)
        );
    }

    [Fact]
    public void TooLarge_IsHalvedToTheAverageOfEachBlock()
    {
        byte[] grey = [0, 10, 100, 100, 20, 30, 100, 101, 1, 2, 200, 200, 2, 2, 200, 204];
        var read = PngPixels.Read(Png(4, 4, Grey, Rows(4, grey)), 2, out int w, out int h);
        Assert.Equal((2, 2), (w, h));
        Assert.Equal([15, 15, 15, 255, 100, 100, 100, 255, 2, 2, 2, 255, 201, 201, 201, 255], read);
    }

    [Fact]
    public void OddSides_AverageThePixelsThatAreThere()
    {
        var read = PngPixels.Read(
            Png(3, 1, Rgba, Rows(12, 0, 0, 0, 0, 10, 20, 30, 40, 7, 8, 9, 255)),
            2,
            out int w,
            out int h
        );
        Assert.Equal((2, 1), (w, h));
        Assert.Equal([5, 10, 15, 20, 7, 8, 9, 255], read);
    }

    [Theory]
    [InlineData(2048, 1024)]
    [InlineData(1024, 1024)]
    [InlineData(4096, 1024)]
    [InlineData(256, 256)]
    public void Size_IsCutByPowersOfTwoOnly(int side, int expected)
    {
        var white = Enumerable.Repeat((byte)255, side * side).ToArray();
        var read = PngPixels.Read(
            Png(side, side, Grey, Rows(side, white)),
            1024,
            out int w,
            out int h
        );
        Assert.Equal((expected, expected), (w, h));
        Assert.Equal(expected * expected * 4, read.Length);
        Assert.True(read.All(b => b == 255));
    }

    [Fact]
    public void OtherKindsOfPng_AreRefused()
    {
        var data = ("IDAT", Zlib(new byte[64]));
        byte[] With(byte[] header) => File(("IHDR", header), data, ("IEND", []));
        Refused("interlaced", With(Header(1, 1, Rgb, interlace: 1)));
        Refused("8-bit", With(Header(1, 1, Rgb, depth: 16)));
        Refused("8-bit", With(Header(1, 1, Grey, depth: 4)));
        Refused("colour type 4", With(Header(1, 1, 4)));
        Refused("size", With(Header(4097, 1, Rgb)));
        Refused("size", With(Header(1, 4097, Rgb)));
        Refused("size", With(Header(0, 1, Rgb)));
        Refused("size", With(Header(-1, 1, Rgb)));
        Refused("filter", Png(1, 1, Grey, [5, 0]));
    }

    [Fact]
    public void NotAPng_IsRefused()
    {
        Refused("not a PNG", []);
        Refused("not a PNG", [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, 0x4A, 0x46, 0x49, 0x46]);
        Assert.Throws<FormatException>(() => PngPixels.Read(default, 1024, out _, out _));
        Refused("IHDR", File(("IDAT", []), ("IEND", [])));
        Refused("IHDR", File(("IHDR", new byte[12]), ("IEND", [])));
    }

    [Fact]
    public void Truncated_IsRefused_WhereverItEnds()
    {
        var png = Png(2, 2, Rgb, Rows(6, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12));
        for (int length = 0; length < png.Length; length++)
            Assert.Throws<FormatException>(() => Read(png[..length]));
    }

    [Fact]
    public void ShortOrBrokenImageData_IsRefused()
    {
        static byte[] With(byte[] data) =>
            File(("IHDR", Header(2, 2, Grey)), ("IDAT", data), ("IEND", []));
        Refused("image data", With([]));
        Refused("image data", With(Zlib([0, 1, 2]))); // one row of two
        Refused("image data", With(Zlib([0, 1, 2, 0, 1, 2])[..5]));
        Refused("image data", With([0x78, 0x9C, 0xFF, 0xFF, 0xFF, 0xFF]));
    }
}
