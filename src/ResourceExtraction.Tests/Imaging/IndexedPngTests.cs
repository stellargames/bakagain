namespace ResourceExtraction.Tests.Imaging;

using System.IO;
using ResourceExtraction.Imaging;
using Xunit;

/// <summary>Fixtures are synthetic, made by Fixtures/make_fixtures.py (per-row filter types forced).</summary>
public class IndexedPngTests {
    static byte[] Load(string n) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Imaging", "Fixtures", n));

    [Fact]
    public void ReadsTheIndicesNotTheColours() {
        Assert.True(IndexedPng.TryRead(Load("indexed-4x3.png"), out var img));
        Assert.Equal((4, 3), (img.Width, img.Height));
        Assert.Equal(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7, 3, 2, 1, 0 }, img.Indices);
    }

    [Fact]
    public void ReadsThePaletteAndTransparency() {
        Assert.True(IndexedPng.TryRead(Load("indexed-4x3.png"), out var img));
        Assert.Equal(8, img.Palette.Length);
        Assert.Equal(((byte)255, (byte)0, (byte)0), img.Palette[1]);
        Assert.Equal(((byte)200, (byte)210, (byte)220), img.Palette[7]);
        Assert.NotNull(img.Alpha);
        Assert.Equal(0, img.Alpha![0]);
        Assert.Equal(new byte[] { 0 }, img.Alpha);
    }

    [Fact]
    public void UndoesEveryFilterType() {
        Assert.True(IndexedPng.TryRead(Load("indexed-4x5-filters.png"), out var img));
        Assert.Equal(new byte[] { 7, 6, 5, 4, 4, 5, 7, 7, 1, 1, 2, 6, 0, 3, 3, 5, 2, 7, 1, 4 }, img.Indices);
        Assert.Null(img.Alpha);
    }

    [Theory]
    [InlineData("rgba-2x2.png")]
    [InlineData("indexed-4bit.png")]
    [InlineData("truncated.png")]
    [InlineData("huge-header.png")]
    [InlineData("bad-zlib.png")]
    [InlineData("bad-plte.png")]
    public void NonIndexedOrBrokenIsNotRead(string name) => Assert.False(IndexedPng.TryRead(Load(name), out _));

    [Fact]
    public void GarbageIsNotRead() => Assert.False(IndexedPng.TryRead(new byte[] { 1, 2, 3 }, out _));
}
