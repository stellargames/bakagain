namespace ResourceExtraction.Tests.Imaging;

using System.IO;
using System.IO.Compression;
using ResourceExtraction.Imaging;
using Xunit;

public class PngEncoderTests {
    [Fact]
    public void PngEncoderRoundTrips() {
        // Indexed: read back by the game's own reader, indices, PLTE and tRNS intact.
        byte[] indices = { 0, 1, 2, 255, 7, 0 };
        var palette = new (byte R, byte G, byte B)[256];
        for (int i = 0; i < 256; i++) {
            palette[i] = ((byte)i, (byte)(255 - i), (byte)(i * 3));
        }
        byte[] indexed = PngEncoder.Indexed(3, 2, indices, palette, new byte[] { 0 });
        Assert.True(IndexedPng.TryRead(indexed, out IndexedImage img));
        Assert.Equal((3, 2), (img.Width, img.Height));
        Assert.Equal(indices, img.Indices);
        Assert.Equal(palette, img.Palette);
        Assert.Equal(new byte[] { 0 }, img.Alpha);

        // RGBA: colour type 6, one zlib IDAT whose scanlines are filter 0 + the pixels.
        byte[] rgba = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        byte[] png = PngEncoder.Rgba(2, 2, rgba);
        Assert.False(IndexedPng.TryRead(png, out _));
        Assert.Equal(6, png[8 + 8 + 9]);   // IHDR colour type
        int pos = 8;
        var idat = new MemoryStream();
        while (pos < png.Length) {
            int len = (png[pos] << 24) | (png[pos + 1] << 16) | (png[pos + 2] << 8) | png[pos + 3];
            if (System.Text.Encoding.ASCII.GetString(png, pos + 4, 4) == "IDAT") {
                idat.Write(png, pos + 8, len);
            }
            pos += 12 + len;
        }
        idat.Position = 0;
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(idat, CompressionMode.Decompress)) {
            z.CopyTo(raw);   // ZLibStream checks the Adler-32
        }
        Assert.Equal(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 0, 9, 10, 11, 12, 13, 14, 15, 16 }, raw.ToArray());
    }
}
