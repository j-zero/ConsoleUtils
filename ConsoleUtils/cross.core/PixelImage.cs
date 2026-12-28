using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

/// <summary>An image as RGBA pixels. Reads and writes PNG without a library, so it works on each system.</summary>
public sealed class PixelImage
{
    static readonly byte[] Signature = { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 };
    const long MaxPixels = 100_000_000;

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public PixelImage(int width, int height, byte[] pixels = null)
    {
        if (width < 1 || height < 1 || (long)width * height > MaxPixels)
            throw new InvalidDataException("The image is empty or too large.");
        (Width, Height, Pixels) = (width, height, pixels ?? new byte[width * height * 4]);
    }

    public static bool IsPng(ReadOnlySpan<byte> data) => data.StartsWith(Signature);

    /// <summary>Interlaced files are not supported.</summary>
    public static PixelImage FromPng(byte[] data)
    {
        if (!IsPng(data))
            throw new InvalidDataException("This is no PNG file.");
        int width = 0, height = 0, depth = 0, type = 0;
        byte[] palette = Array.Empty<byte>(), alpha = Array.Empty<byte>();
        var packed = new MemoryStream();
        for (int at = 8; at + 12 <= data.Length;)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at));
            if (length > data.Length - at - 12)
                throw new InvalidDataException("The PNG file is damaged.");
            var chunk = data.AsSpan(at + 8, (int)length);
            string name = System.Text.Encoding.ASCII.GetString(data, at + 4, 4);
            if (name == "IHDR" && length >= 13)
            {
                width = BinaryPrimitives.ReadInt32BigEndian(chunk);
                height = BinaryPrimitives.ReadInt32BigEndian(chunk.Slice(4));
                (depth, type) = (chunk[8], chunk[9]);
                if (chunk[12] != 0)
                    throw new InvalidDataException("Interlaced PNG files are not supported.");
            }
            else if (name == "PLTE") palette = chunk.ToArray();
            else if (name == "tRNS") alpha = chunk.ToArray();
            else if (name == "IDAT") packed.Write(chunk);
            else if (name == "IEND") break;
            at += 12 + (int)length;
        }
        var image = new PixelImage(width, height);
        int channels = type switch { 0 or 3 => 1, 2 => 3, 4 => 2, 6 => 4, _ => throw new InvalidDataException("The PNG file is damaged.") };
        if (depth is not (1 or 2 or 4 or 8 or 16) || depth < 8 && channels > 1)
            throw new InvalidDataException("The PNG file is damaged.");

        int size = Math.Max(1, channels * depth / 8), stride = (int)(((long)width * channels * depth + 7) / 8);
        packed.Position = 0;
        using var unpacked = new ZLibStream(packed, CompressionMode.Decompress);
        byte[] line = new byte[stride], before = new byte[stride];
        for (int y = 0; y < height; y++)
        {
            int filter = unpacked.ReadByte();
            try { unpacked.ReadExactly(line); }
            catch (EndOfStreamException) { throw new InvalidDataException("The PNG file is damaged."); }
            for (int i = 0; i < stride; i++)
            {
                int left = i >= size ? line[i - size] : 0, up = before[i], corner = i >= size ? before[i - size] : 0;
                line[i] += (byte)(filter switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) / 2, 4 => Paeth(left, up, corner), _ => throw new InvalidDataException("The PNG file is damaged.") });
            }
            for (int x = 0; x < width; x++)
            {
                int Sample(int channel) // 16 bits: the higher byte is enough
                {
                    if (depth >= 8) return line[(x * channels + channel) * depth / 8];
                    return line[x * depth / 8] >> (8 - depth - x * depth % 8) & (1 << depth) - 1;
                }
                byte r, g, b, a = 255;
                if (type == 3)
                {
                    int index = Sample(0);
                    if (index * 3 + 2 >= palette.Length)
                        throw new InvalidDataException("The PNG file is damaged.");
                    (r, g, b, a) = (palette[index * 3], palette[index * 3 + 1], palette[index * 3 + 2], index < alpha.Length ? alpha[index] : (byte)255);
                }
                else if (channels <= 2)
                {
                    r = g = b = (byte)(depth < 8 ? Sample(0) * 255 / ((1 << depth) - 1) : Sample(0));
                    if (channels == 2) a = (byte)Sample(1);
                }
                else
                {
                    (r, g, b) = ((byte)Sample(0), (byte)Sample(1), (byte)Sample(2));
                    if (channels == 4) a = (byte)Sample(3);
                }
                int to = (y * width + x) * 4;
                (image.Pixels[to], image.Pixels[to + 1], image.Pixels[to + 2], image.Pixels[to + 3]) = (r, g, b, a);
            }
            (line, before) = (before, line);
        }
        return image;
    }

    static int Paeth(int left, int up, int corner)
    {
        int p = left + up - corner, a = Math.Abs(p - left), b = Math.Abs(p - up), c = Math.Abs(p - corner);
        return a <= b && a <= c ? left : b <= c ? up : corner;
    }

    public byte[] ToPng()
    {
        var output = new MemoryStream();
        output.Write(Signature);
        void Chunk(string name, ReadOnlySpan<byte> content)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, content.Length);
            output.Write(number);
            byte[] body = new byte[4 + content.Length];
            System.Text.Encoding.ASCII.GetBytes(name, body);
            content.CopyTo(body.AsSpan(4));
            output.Write(body);
            BinaryPrimitives.WriteUInt32BigEndian(number, Crc(body));
            output.Write(number);
        }
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Height);
        (header[8], header[9]) = (8, 6);
        Chunk("IHDR", header);
        var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, true))
        {
            int stride = Width * 4;
            byte[] line = new byte[stride + 1];
            line[0] = 2; // the difference to the line above, screenshots get small with it
            for (int y = 0; y < Height; y++)
            {
                for (int i = 0; i < stride; i++)
                    line[i + 1] = (byte)(Pixels[y * stride + i] - (y > 0 ? Pixels[(y - 1) * stride + i] : 0));
                zip.Write(line);
            }
        }
        Chunk("IDAT", packed.ToArray());
        Chunk("IEND", default);
        return output.ToArray();
    }

    static uint Crc(byte[] data)
    {
        uint crc = uint.MaxValue;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++)
                crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }

    /// <summary>A bitmap of the Windows clipboard (CF_DIB) with 24 or 32 bits for each pixel.</summary>
    public static PixelImage FromDib(byte[] data)
    {
        if (data.Length < 40)
            throw new InvalidDataException("The bitmap is damaged.");
        int Int(int at) => at + 4 <= data.Length ? BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at)) : throw new InvalidDataException("The bitmap is damaged.");
        int header = Int(0), width = Int(4), height = Int(8), bits = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(14)), compression = Int(16), colors = Int(32);
        if (bits is not (24 or 32) || compression is not (0 or 3) || header < 40 || colors < 0 || colors > 256 || height == int.MinValue)
            throw new InvalidDataException($"Bitmaps with {bits} bits are not supported.");
        uint red = 0xff0000, green = 0xff00, blue = 0xff;
        long start = (long)header + colors * 4;
        if (compression == 3)
        {
            (red, green, blue) = ((uint)Int(40), (uint)Int(44), (uint)Int(48)); // behind a small header, inside of a large one
            if (header == 40) start += 12;
            if (red == 0 || green == 0 || blue == 0)
                throw new InvalidDataException("The bitmap is damaged.");
        }
        var image = new PixelImage(width, Math.Abs(height));
        long stride = ((long)width * bits + 31) / 32 * 4;
        if (start + stride * image.Height > data.Length)
            throw new InvalidDataException("The bitmap is damaged.");
        for (int y = 0; y < image.Height; y++)
        {
            long line = start + stride * (height > 0 ? image.Height - 1 - y : y); // normally from the bottom to the top
            for (int x = 0; x < width; x++)
            {
                int from = (int)(line + x * bits / 8), to = (y * width + x) * 4;
                uint value = bits == 32 ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(from)) : (uint)(data[from] | data[from + 1] << 8 | data[from + 2] << 16);
                byte Part(uint mask) => (byte)((ulong)((value & mask) >> System.Numerics.BitOperations.TrailingZeroCount(mask)) * 255 / (mask >> System.Numerics.BitOperations.TrailingZeroCount(mask)));
                // the fourth byte is not always transparency, most programs leave it 0
                (image.Pixels[to], image.Pixels[to + 1], image.Pixels[to + 2], image.Pixels[to + 3]) = (Part(red), Part(green), Part(blue), 255);
            }
        }
        return image;
    }

    /// <summary>Lines of upper half blocks: the foreground is the upper pixel, the background the lower one. Colors are RRGGBB.</summary>
    /// <param name="background">For transparent parts.</param>
    public List<(string Upper, string Lower)[]> ToBlocks(int maxWidth, int maxHeight, string background = "000000")
    {
        double scale = Math.Min(1, Math.Min((double)maxWidth / Width, maxHeight * 2.0 / Height));
        int columns = Math.Max(1, (int)(Width * scale)), rows = Math.Clamp((int)Math.Round(Height * scale / 2), 1, Math.Max(1, maxHeight));
        int back = Convert.ToInt32(background, 16);
        string Color(int x, int y)
        {
            // the average of all pixels that belong to this one
            int x1 = (int)((long)x * Width / columns), x2 = Math.Max(x1 + 1, (int)((long)(x + 1) * Width / columns));
            int y1 = Math.Min(Height - 1, (int)((long)y * Height / (rows * 2))), y2 = Math.Max(y1 + 1, (int)((long)(y + 1) * Height / (rows * 2)));
            long r = 0, g = 0, b = 0, count = 0;
            int step = Math.Max(1, Math.Min(x2 - x1, y2 - y1) / 8); // enough for large images
            for (int py = y1; py < y2; py += step)
                for (int px = x1; px < x2; px += step, count++)
                {
                    int at = (py * Width + px) * 4, a = Pixels[at + 3];
                    r += (Pixels[at] * a + (back >> 16) * (255 - a)) / 255;
                    g += (Pixels[at + 1] * a + (back >> 8 & 255) * (255 - a)) / 255;
                    b += (Pixels[at + 2] * a + (back & 255) * (255 - a)) / 255;
                }
            return $"{r / count:x2}{g / count:x2}{b / count:x2}";
        }
        var result = new List<(string, string)[]>();
        for (int row = 0; row < rows; row++)
        {
            var line = new (string, string)[columns];
            for (int x = 0; x < columns; x++)
                line[x] = (Color(x, row * 2), Color(x, row * 2 + 1));
            result.Add(line);
        }
        return result;
    }
}
