namespace ResourceExtraction.Imaging;

using System;
using System.IO;
using System.IO.Compression;

/// <summary>An 8-bit palette image with its palette indices kept. <see cref="Alpha"/> is the tRNS table
/// (per palette entry; entries beyond its length are opaque), null when the PNG has none.</summary>
public sealed record IndexedImage(int Width, int Height, byte[] Indices, (byte R, byte G, byte B)[] Palette, byte[]? Alpha = null);

/// <summary>Engine-free reader for 8-bit indexed PNGs (colour type 3), for sheets whose palette indices must
/// survive loading (Unity's LoadImage drops them). Anything else yields false, never an exception.
/// CRCs are not checked. Interlaced (Adam7) PNGs are not supported (false).</summary>
public static class IndexedPng {
    static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool TryRead(byte[] png, out IndexedImage image) {
        image = null!;
        try {
            return Read(png, out image);
        } catch (Exception e) when (e is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException) {
            return false;
        }
    }

    static bool Read(byte[] png, out IndexedImage image) {
        image = null!;
        if (png.Length < 8) return false;
        for (var i = 0; i < 8; i++) if (png[i] != Signature[i]) return false;

        int w = 0, h = 0;
        var haveHeader = false;
        (byte R, byte G, byte B)[]? palette = null;
        byte[]? alpha = null;
        var idat = new MemoryStream();
        var pos = 8;
        while (pos + 8 <= png.Length) {
            var len = (png[pos] << 24) | (png[pos + 1] << 16) | (png[pos + 2] << 8) | png[pos + 3];
            var type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            var start = pos + 8;
            if (len < 0 || start + (long)len + 4 > png.Length) return false; // truncated chunk (+4 = CRC)
            switch (type) {
                case "IHDR":
                    if (len != 13) return false;
                    w = (png[start] << 24) | (png[start + 1] << 16) | (png[start + 2] << 8) | png[start + 3];
                    h = (png[start + 4] << 24) | (png[start + 5] << 16) | (png[start + 6] << 8) | png[start + 7];
                    // bit depth 8, colour type 3, deflate, adaptive filter, not interlaced
                    if (png[start + 8] != 8 || png[start + 9] != 3 || png[start + 10] != 0 || png[start + 11] != 0 || png[start + 12] != 0) return false;
                    if (w <= 0 || h <= 0 || (long)w * h > 1 << 24) return false;
                    haveHeader = true;
                    break;
                case "PLTE":
                    if (len % 3 != 0 || len / 3 > 256) return false;
                    palette = new (byte, byte, byte)[len / 3];
                    for (var i = 0; i < palette.Length; i++) palette[i] = (png[start + 3 * i], png[start + 3 * i + 1], png[start + 3 * i + 2]);
                    break;
                case "tRNS":
                    alpha = new byte[len];
                    Array.Copy(png, start, alpha, 0, len);
                    break;
                case "IDAT":
                    idat.Write(png, start, len);
                    break;
            }
            pos = start + len + 4;
            if (type == "IEND") break;
        }
        if (!haveHeader || palette == null || idat.Length < 3) return false;

        // Deflate's best ratio is ~1032:1; a header promising more than the IDAT can hold is crafted (avoids huge allocations).
        if ((long)(w + 1) * h > idat.Length * 1100) return false;
        var stride = w;
        var raw = new byte[(stride + 1) * h];
        idat.Position = 2; // skip the zlib header; DeflateStream takes the raw deflate data
        using (var z = new DeflateStream(idat, CompressionMode.Decompress)) {
            var got = 0;
            while (got < raw.Length) {
                var n = z.Read(raw, got, raw.Length - got);
                if (n == 0) return false; // short: wrong decompressed length
                got += n;
            }
            if (z.ReadByte() != -1) return false; // long
        }

        var px = new byte[stride * h];
        for (var y = 0; y < h; y++) {
            var ft = raw[y * (stride + 1)];
            var src = y * (stride + 1) + 1;
            var dst = y * stride;
            for (var x = 0; x < stride; x++) {
                int a = x > 0 ? px[dst + x - 1] : 0;
                int b = y > 0 ? px[dst - stride + x] : 0;
                int c = x > 0 && y > 0 ? px[dst - stride + x - 1] : 0;
                int pred;
                switch (ft) {
                    case 0: pred = 0; break;
                    case 1: pred = a; break;
                    case 2: pred = b; break;
                    case 3: pred = (a + b) / 2; break;
                    case 4:
                        var p = a + b - c;
                        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                        pred = pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
                        break;
                    default: return false;
                }
                px[dst + x] = (byte)(raw[src + x] + pred);
            }
        }
        image = new IndexedImage(w, h, px, palette, alpha);
        return true;
    }
}
