namespace ResourceExtraction.Tests.Aseprite;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameData.Resources.Animation;
using GameData.Resources.Image;
using ResourceExtraction.Aseprite;
using ResourceExtraction.Imaging;
using Xunit;

public class CreaturePackageComposerTests {
    private static readonly (byte, byte, byte)[] Pal = new (byte, byte, byte)[256];

    // A 2x2 original image (indices 1,2 / 3,4) at the canonical scale.
    private static ImageSet Set(string id) {
        int w = 2 * AspectCorrection.VgaScaleX, h = 2 * AspectCorrection.VgaScaleY;
        var data = new byte[w * h];
        for (int y = 0; y < h; y++) {
            for (int x = 0; x < w; x++) {
                data[y * w + x] = (byte)(1 + (y / AspectCorrection.VgaScaleY) * 2 + x / AspectCorrection.VgaScaleX);
            }
        }
        return new ImageSet(id) { Images = { new BmImage(id + "_0") { Width = w, Height = h, BitMapData = data } } };
    }

    // 8x8 sheet; frame 0 at rect (2,3,4,4).
    private static readonly PackageFrame Frame0 = new(new SheetRect(2, 3, 4, 4), new SheetRect(0, 0, 4, 4), new SheetSize(4, 4), (0, 0), 1);

    private static CreaturePackage Package(string key, int atX = 1, int atY = 1, int index = 0, PackageFrame? frame = null) {
        frame ??= Frame0;
        return new CreaturePackage("T") {
            Scale = 1, Frames = new[] { frame },
            IndexedSheet = new PackageIndexedSheet(8, 8, new byte[64], Pal),
            FromOriginal = new Dictionary<int, OriginalFrameRef> { [0] = new OriginalFrameRef(key, index, atX, atY) },
        };
    }

    private static byte[] Lut() => Enumerable.Range(0, 256).Select(i => (byte)(i + 10)).ToArray();

    [Fact]
    public void TheNamedImageIsCopiedIntoItsRectAtItsOffset() {
        PackageIndexedSheet r = CreaturePackageComposer.Compose(Package("GOB1"), _ => Set("GOB1"), _ => null);
        var expected = new byte[64];
        expected[4 * 8 + 3] = 1; expected[4 * 8 + 4] = 2; expected[5 * 8 + 3] = 3; expected[5 * 8 + 4] = 4;
        Assert.Equal(expected, r.Indices);
    }

    [Fact]
    public void AColourSetKeyAppliesItsLutToTheCopyOnly() {
        ImageSet set = Set("GOB1");
        byte[] before = (byte[])set.Images[0].BitMapData!.Clone();
        PackageIndexedSheet r = CreaturePackageComposer.Compose(Package("GOB1_CS2"), s => s == "GOB1" ? set : null, n => n == 2 ? Lut() : null);
        Assert.Equal(11, r.Indices[4 * 8 + 3]);
        Assert.Equal(14, r.Indices[5 * 8 + 4]);
        Assert.Equal(before, set.Images[0].BitMapData);
    }

    [Fact]
    public void AMissingImageIsInvalid() {
        var e = Assert.Throws<InvalidDataException>(() => CreaturePackageComposer.Compose(Package("GOB1", index: 5), _ => Set("GOB1"), _ => null));
        Assert.Contains("T", e.Message);
        Assert.Throws<InvalidDataException>(() => CreaturePackageComposer.Compose(Package("GOB1"), _ => null, _ => null));
        Assert.Throws<InvalidDataException>(() => CreaturePackageComposer.Compose(Package("GOB1_CS2"), _ => Set("GOB1"), _ => null));
    }

    [Fact]
    public void AnImageThatDoesNotFitIsInvalid() {
        Assert.Throws<InvalidDataException>(() => CreaturePackageComposer.Compose(Package("GOB1", atX: 3), _ => Set("GOB1"), _ => null));
        Assert.Throws<InvalidDataException>(() => CreaturePackageComposer.Compose(Package("GOB1", atY: -1), _ => Set("GOB1"), _ => null));
    }

    // At is on the untrimmed canvas; a trimmed frame's rect is not that canvas, so the paste would land off the anchor.
    [Fact]
    public void ATrimmedReferencedFrameIsInvalid() {
        CreaturePackage Trimmed(PackageFrame t) => Package("GOB1", frame: t);
        var e = Assert.Throws<InvalidDataException>(() => CreaturePackageComposer.Compose(
            Trimmed(Frame0 with { SpriteSourceSize = new SheetRect(1, 0, 4, 4), SourceSize = new SheetSize(5, 4) }), _ => Set("GOB1"), _ => null));
        Assert.Contains("Trim", e.Message);
        Assert.Throws<InvalidDataException>(() => CreaturePackageComposer.Compose(
            Trimmed(Frame0 with { SourceSize = new SheetSize(4, 6) }), _ => Set("GOB1"), _ => null));
    }

    [Fact]
    public void ThePackageItselfIsNotChanged() {
        CreaturePackage p = Package("GOB1");
        CreaturePackageComposer.Compose(p, _ => Set("GOB1"), _ => null);
        Assert.All(p.IndexedSheet!.Indices, b => Assert.Equal(0, b));
    }

    // Aseprite's "Merge Duplicates" gives the empty referenced frames one shared rect; each paste would overwrite the last.
    [Fact]
    public void TwoReferencedFramesSharingSheetPixelsAreInvalid() {
        var a = new PackageFrame(new SheetRect(0, 0, 4, 4), new SheetRect(0, 0, 4, 4), new SheetSize(4, 4), (0, 0), 1);
        var b = new PackageFrame(new SheetRect(3, 3, 4, 4), new SheetRect(0, 0, 4, 4), new SheetSize(4, 4), (0, 0), 1);
        CreaturePackage Two(PackageFrame second) => new("T") {
            Scale = 1, Frames = new[] { a, second },
            IndexedSheet = new PackageIndexedSheet(8, 8, new byte[64], Pal),
            FromOriginal = new Dictionary<int, OriginalFrameRef> {
                [0] = new OriginalFrameRef("GOB1", 0, 0, 0), [1] = new OriginalFrameRef("GOB1", 0, 0, 0),
            },
        };
        var e = Assert.Throws<InvalidDataException>(() => CreaturePackageComposer.Compose(Two(b), _ => Set("GOB1"), _ => null));
        Assert.Contains("Creature package T", e.Message);
        Assert.Contains("overlap", e.Message);

        CreaturePackageComposer.Compose(Two(b with { SheetRect = new SheetRect(4, 4, 4, 4) }), _ => Set("GOB1"), _ => null); // control: side by side
    }
}
