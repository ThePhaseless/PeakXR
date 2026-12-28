using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace PeakXR.Core;

/// <summary>
/// Turns the PNG inside a runtime's controller model into pixels. Unity's own decoder runs on the main thread only,
/// where one 2048 px image costs several frames; this one keeps no state, so a worker can run it. It reads the
/// 8-bit, non-interlaced kinds those models use and throws <see cref="FormatException"/> with the reason for
/// anything else. Checksums are not verified: the bytes come from the runtime's memory, not over a wire.
/// </summary>
public static class PngPixels
{
    const int MaxSide = 4096;
    const uint HeaderChunk = 0x49484452; // "IHDR"
    const uint PaletteChunk = 0x504C5445; // "PLTE"
    const uint AlphaChunk = 0x74524E53; // "tRNS"
    const uint DataChunk = 0x49444154; // "IDAT"
    const uint EndChunk = 0x49454E44; // "IEND"

    static ReadOnlySpan<byte> Signature => new byte[] { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10 };

    /// <summary>The image as RGBA bytes, first row on top. A side longer than <paramref name="maxSize"/> halves the
    /// image until both fit.</summary>
    public static byte[] Read(ArraySegment<byte> png, int maxSize, out int width, out int height)
    {
        if (maxSize < 1)
            throw new ArgumentOutOfRangeException(nameof(maxSize));
        using var packed = new MemoryStream();
        var image = Chunks(png, packed);
        if (packed.Length < 2)
            throw Fail("no image data");
        packed.Position = 2; // the zlib header; DeflateStream wants the bare data
        try
        {
            using var scan = new DeflateStream(packed, CompressionMode.Decompress);
            return Pixels(scan, image, maxSize, out width, out height);
        }
        catch (Exception e) when (e is InvalidDataException or IOException) // Mono throws the second
        {
            throw new FormatException("PNG: broken image data", e);
        }
    }

    struct Header
    {
        public int Width;
        public int Height;
        public int Channels;

        /// <summary>256 RGBA colours, or null when the pixels hold their own.</summary>
        public byte[] Palette;
        public int Colours;
    }

    /// <summary>Reads the header and palette and joins the image data into <paramref name="packed"/>. Stops at IEND:
    /// the runtime pads its images with zeros.</summary>
    static Header Chunks(ArraySegment<byte> png, MemoryStream packed)
    {
        ReadOnlySpan<byte> data = png;
        if (!data.StartsWith(Signature))
            throw Fail("not a PNG file");
        var image = new Header();
        int at = Signature.Length;
        while (true)
        {
            // Length, name and CRC take 12 bytes around the chunk's own.
            long room = data.Length - at - 12L;
            if (room < 0 || BinaryPrimitives.ReadUInt32BigEndian(data[at..]) > room)
                throw Fail("file is truncated");
            int length = BinaryPrimitives.ReadInt32BigEndian(data[at..]);
            uint name = BinaryPrimitives.ReadUInt32BigEndian(data[(at + 4)..]);
            var body = data.Slice(at + 8, length);
            if (image.Channels == 0)
                image = name == HeaderChunk ? ReadHeader(body) : throw Fail("IHDR is not first");
            else if (name == PaletteChunk && image.Palette != null)
                image.Colours = ReadPalette(body, image.Palette);
            else if (name == AlphaChunk && image.Palette != null)
            {
                for (int i = 0; i < Math.Min(length, 256); i++)
                    image.Palette[i * 4 + 3] = body[i];
            }
            else if (name == DataChunk)
                packed.Write(body);
            else if (name == EndChunk)
                break;
            at += length + 12;
        }
        if (image.Palette != null && image.Colours == 0)
            throw Fail("no PLTE");
        return image;
    }

    static Header ReadHeader(ReadOnlySpan<byte> body)
    {
        if (body.Length != 13)
            throw Fail("IHDR has a wrong length");
        uint width = BinaryPrimitives.ReadUInt32BigEndian(body);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
        if (width is 0 or > MaxSide || height is 0 or > MaxSide)
            throw Fail("size " + width + " x " + height + " is out of range");
        if (body[8] != 8)
            throw Fail("not 8-bit");
        if (body[12] != 0)
            throw Fail("interlaced");
        int type = body[9];
        var image = new Header
        {
            Width = (int)width,
            Height = (int)height,
            Channels = type switch
            {
                0 or 3 => 1,
                2 => 3,
                6 => 4,
                _ => throw Fail("colour type " + type),
            },
        };
        if (type == 3)
        {
            image.Palette = new byte[256 * 4];
            Array.Fill(image.Palette, (byte)255);
        }
        return image;
    }

    static int ReadPalette(ReadOnlySpan<byte> body, byte[] palette)
    {
        int colours = body.Length / 3;
        if (body.Length % 3 != 0 || colours is 0 or > 256)
            throw Fail("PLTE has a wrong length");
        for (int i = 0; i < colours; i++)
            body.Slice(i * 3, 3).CopyTo(palette.AsSpan(i * 4));
        return colours;
    }

    /// <summary>Unpacks row by row and averages blocks on the way, so only the reduced image is ever held.</summary>
    static byte[] Pixels(Stream scan, Header image, int maxSize, out int width, out int height)
    {
        int block = 1;
        while (Blocks(Math.Max(image.Width, image.Height), block) > maxSize)
            block *= 2;
        width = Blocks(image.Width, block);
        height = Blocks(image.Height, block);
        var pixels = new byte[width * height * 4];
        var sums = new uint[width * 4];
        // One pixel of zeros in front of each row stands for the missing left neighbour.
        int size = image.Channels;
        var row = new byte[size + image.Width * size];
        var above = new byte[row.Length];
        for (int y = 0; y < image.Height; y++)
        {
            // The filter byte lands on the last of those zeros.
            Fill(scan, row, size - 1);
            int filter = row[size - 1];
            row[size - 1] = 0;
            Unfilter(filter, row, above, size);
            AddRow(row, image, block, sums);
            int rows = y % block + 1;
            if (rows == block || y == image.Height - 1)
            {
                Average(sums, image.Width, block, rows, pixels.AsSpan(y / block * width * 4));
                Array.Clear(sums, 0, sums.Length);
            }
            (row, above) = (above, row);
        }
        return pixels;
    }

    static int Blocks(int side, int block) => (side + block - 1) / block;

    static void Fill(Stream scan, byte[] row, int from)
    {
        while (from < row.Length)
        {
            int read = scan.Read(row, from, row.Length - from);
            if (read <= 0)
                throw Fail("image data ends early");
            from += read;
        }
    }

    static void Unfilter(int filter, byte[] row, byte[] above, int size)
    {
        switch (filter)
        {
            case 0:
                break;
            case 1:
                for (int i = size; i < row.Length; i++)
                    row[i] += row[i - size];
                break;
            case 2:
                for (int i = size; i < row.Length; i++)
                    row[i] += above[i];
                break;
            case 3:
                for (int i = size; i < row.Length; i++)
                    row[i] += (byte)((row[i - size] + above[i]) / 2);
                break;
            case 4:
                for (int i = size; i < row.Length; i++)
                    row[i] += Paeth(row[i - size], above[i], above[i - size]);
                break;
            default:
                throw Fail("unknown filter " + filter);
        }
    }

    /// <summary>Whichever neighbour is nearest to left + up - corner; ties go in that order (PNG spec 9.4).</summary>
    static byte Paeth(byte left, byte up, byte corner)
    {
        int toLeft = Math.Abs(up - corner);
        int toUp = Math.Abs(left - corner);
        int toCorner = Math.Abs(left + up - 2 * corner);
        if (toLeft <= toUp && toLeft <= toCorner)
            return left;
        return toUp <= toCorner ? up : corner;
    }

    static void AddRow(byte[] row, in Header image, int block, uint[] sums)
    {
        int size = image.Channels;
        for (int x = 0; x < image.Width; x++)
        {
            int from = size + x * size;
            int to = x / block * 4;
            var source = row;
            if (image.Palette != null)
            {
                if (row[from] >= image.Colours)
                    throw Fail("colour " + row[from] + " is past the palette");
                from = row[from] * 4;
                source = image.Palette;
            }
            bool grey = size == 1 && image.Palette == null;
            sums[to] += source[from];
            sums[to + 1] += source[grey ? from : from + 1];
            sums[to + 2] += source[grey ? from : from + 2];
            sums[to + 3] += size == 4 || image.Palette != null ? source[from + 3] : 255u;
        }
    }

    // shortcut: sRGB average, fine for letters; average in linear light if edges look thin
    static void Average(uint[] sums, int sourceWidth, int block, int rows, Span<byte> pixels)
    {
        for (int i = 0; i < sums.Length; i++)
        {
            // The last block of an odd side holds fewer pixels.
            uint count = (uint)(Math.Min(block, sourceWidth - i / 4 * block) * rows);
            pixels[i] = (byte)((sums[i] + count / 2) / count);
        }
    }

    static FormatException Fail(string reason) => new("PNG: " + reason);
}
