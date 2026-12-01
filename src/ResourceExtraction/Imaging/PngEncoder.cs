namespace ResourceExtraction.Imaging;

using System;
using System.IO;
using System.IO.Compression;
using System.Text;

/// <summary>Minimal engine-free PNG encoder: 8-bit indexed (colour type 3, PLTE + optional tRNS) or 8-bit RGBA
/// (colour type 6), filter 0, one zlib IDAT (DeflateStream + Adler-32, as netstandard2.1 has no ZLibStream).
/// <see cref="IndexedPng.TryRead"/> reads the indexed form back.</summary>
public static class PngEncoder {
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Indexed(int width, int height, byte[] indices, (byte R, byte G, byte B)[] palette, byte[]? alpha = null) {
        if (indices.Length != width * height || palette.Length == 0 || palette.Length > 256) {
            throw new ArgumentException("indices must be width x height and the palette 1..256 entries");
        }
        var plte = new byte[palette.Length * 3];
        for (int i = 0; i < palette.Length; i++) {
            (plte[3 * i], plte[3 * i + 1], plte[3 * i + 2]) = palette[i];
        }
        return Encode(width, height, 3, 1, indices, plte, alpha);
    }

    public static byte[] Rgba(int width, int height, byte[] rgba) {
        if (rgba.Length != width * height * 4) {
            throw new ArgumentException("rgba must be width x height x 4");
        }
        return Encode(width, height, 6, 4, rgba, null, null);
    }

    private static byte[] Encode(int width, int height, byte colourType, int bytesPerPixel, byte[] pixels, byte[]? plte, byte[]? trns) {
        var png = new MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
        var ihdr = new byte[13];
        WriteBe(ihdr, 0, (uint)width);
        WriteBe(ihdr, 4, (uint)height);
        ihdr[8] = 8;
        ihdr[9] = colourType;
        Chunk(png, "IHDR", ihdr);
        if (plte != null) {
            Chunk(png, "PLTE", plte);
        }
        if (trns != null) {
            Chunk(png, "tRNS", trns);
        }

        int stride = width * bytesPerPixel;
        var raw = new byte[(stride + 1) * height];
        for (int y = 0; y < height; y++) {
            Array.Copy(pixels, y * stride, raw, y * (stride + 1) + 1, stride);   // filter byte 0 = none
        }
        var z = new MemoryStream();
        z.WriteByte(0x78);
        z.WriteByte(0x9C);
        using (var deflate = new DeflateStream(z, CompressionLevel.Optimal, leaveOpen: true)) {
            deflate.Write(raw, 0, raw.Length);
        }
        var adler = new byte[4];
        WriteBe(adler, 0, Adler32(raw));
        z.Write(adler, 0, 4);
        Chunk(png, "IDAT", z.ToArray());
        Chunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data) {
        var head = new byte[8];
        WriteBe(head, 0, (uint)data.Length);
        Encoding.ASCII.GetBytes(type, 0, 4, head, 4);
        s.Write(head, 0, 8);
        s.Write(data, 0, data.Length);
        uint c = 0xFFFFFFFF;
        for (int i = 4; i < 8; i++) c = CrcTable[(c ^ head[i]) & 0xFF] ^ (c >> 8);
        foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        var crc = new byte[4];
        WriteBe(crc, 0, c ^ 0xFFFFFFFF);
        s.Write(crc, 0, 4);
    }

    private static uint Adler32(byte[] data) {
        uint a = 1, b = 0;
        for (int i = 0; i < data.Length;) {
            int end = Math.Min(data.Length, i + 5552);   // the longest run before b can overflow 32 bits
            for (; i < end; i++) {
                a += data[i];
                b += a;
            }
            a %= 65521;
            b %= 65521;
        }
        return (b << 16) | a;
    }

    private static void WriteBe(byte[] buf, int offset, uint value) {
        buf[offset] = (byte)(value >> 24);
        buf[offset + 1] = (byte)(value >> 16);
        buf[offset + 2] = (byte)(value >> 8);
        buf[offset + 3] = (byte)value;
    }

    private static uint[] BuildCrcTable() {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++) {
            uint c = n;
            for (int k = 0; k < 8; k++) {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }
        return table;
    }
}
