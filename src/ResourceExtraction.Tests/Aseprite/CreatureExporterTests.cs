namespace ResourceExtraction.Tests.Aseprite;

using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Text.Json;
using GameData.Resources.Animation;
using GameData.Resources.Combat;
using GameData.Resources.Creature;
using GameData.Resources.Image;
using GameData.Resources.World;
using ResourceExtraction.Aseprite;
using ResourceExtraction.Extractors;
using ResourceExtraction.Imaging;
using ResourceExtraction.Providers;
using Xunit;
using Xunit.Abstractions;

public class CreatureExporterTests(ITestOutputHelper output) {
    private static readonly CreatureAnimationRules Rules = CreatureAnimationRules.CreateShipped();
    private static readonly int[] Rolls = { int.MinValue, -9, -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 15, 1234567, int.MaxValue };

    [Fact]
    public void WriterOutputReadsBackIdentically() {
        var sheet = new AsepriteSheet(
            new[] {
                new AsepriteFrame("gob 0", new SheetRect(2, 2, 30, 40), false, new SheetRect(0, 0, 30, 40), new SheetSize(30, 40), 480),
                new AsepriteFrame("gob 1", new SheetRect(34, 2, 20, 10), true, new SheetRect(5, 6, 20, 10), new SheetSize(30, 40), 240),
            },
            new[] {
                new AsepriteTag("idle_0", 0, 0, PlayDirection.PingPong, "{\"random\":[480,900],\"first\":420}"),
                new AsepriteTag("swing_2", 1, 1, PlayDirection.Forward, null),
                new AsepriteTag("other", 0, 1, PlayDirection.Reverse, null),
            },
            new[] {
                new AsepriteSlice("anchor", new[] {
                    new AsepriteSliceKey(0, new SheetRect(0, 0, 30, 40), (15, 38)),
                    new AsepriteSliceKey(1, new SheetRect(1, 2, 3, 4), null),
                }),
            },
            "gob.png", new SheetSize(56, 44));

        AsepriteSheet back = AsepriteReader.Read(AsepriteWriter.Write(sheet));

        Assert.Equal(sheet.Frames, back.Frames);
        Assert.Equal(sheet.Tags, back.Tags);
        Assert.Equal(sheet.Image, back.Image);
        Assert.Equal(sheet.Size, back.Size);
        Assert.Single(back.Slices);
        Assert.Equal("anchor", back.Slices[0].Name);
        Assert.Equal(sheet.Slices[0].Keys, back.Slices[0].Keys);
    }

    [SkippableFact]
    public void TheExportedGoblinPlaysLikeTheRules() {
        string? game = GameDir();
        Skip.If(game == null, "OriginalGame/ not found");
        var provider = new GeneralResourceProvider(game!);
        string tmp = TempDir();
        try {
            CreatureExporter.Export(provider, "GOB", tmp, rgba: false);
            (CreaturePackage p, IndexedImage sheet) = ReadPackage(Path.Combine(tmp, "Creatures", "GOB"), "GOB");
            Assert.Equal(Z01(provider), sheet.Palette);
            Assert.Equal(0, sheet.Alpha![0]);

            int runs = AssertPlaysLikeTheOriginal(provider, p, sheet, 53);
            Assert.Equal(5 * 8, runs);   // idle, death, swing, thrust, crossbow (the goblin has no wind-up or cast mesh)
        } finally {
            Directory.Delete(tmp, true);
        }
    }

    /// <summary>Per frame, the package's world size per original pixel (its FrameSizes entry, else PixelSize) against
    /// the original face's own, for every creature through the package the game picks (its number, else its set), over
    /// every frame its runs play. Prints the worst per creature.</summary>
    [SkippableFact]
    public void ExportedSizesStayWithinFivePercent() {
        string? game = GameDir();
        Skip.If(game == null, "OriginalGame/ not found");
        var provider = new GeneralResourceProvider(game!);
        string tmp = TempDir();
        try {
            CreatureExporter.Export(provider, "all", tmp, rgba: false);
            ZoneTable table = Table(provider);
            double worst = 0;
            foreach (CreatureSprite c in Bitmaps(provider).Creatures.Where(c => c.SpriteKeys.Count > 0).OrderBy(c => c.CreatureId)) {
                ZoneTableEntry? entry = table.Entries.FirstOrDefault(e => e.Index == c.CreatureId);
                if (entry == null) {
                    continue;
                }
                string id = Directory.Exists(Path.Combine(tmp, "Creatures", c.CreatureId.ToString())) ? c.CreatureId.ToString() : CreatureExporter.SetOf(c.SpriteKeys[0]);
                (CreaturePackage p, _) = ReadPackage(Path.Combine(tmp, "Creatures", id), id);
                double max = 0;
                int frames = 0;
                foreach ((CreatureAnimationKind kind, AnimationRule rule) in Rules.Animations) {
                    MeshRecord? mesh = entry.Dat.Lods[0].Meshes.FirstOrDefault(m => m.RuntimeFlagsIndex == rule.Slot);
                    if (mesh == null || c.SpriteKeys.Count <= rule.Bitmap) {
                        continue;
                    }
                    ImageSet images = Images(provider, c.SpriteKeys[rule.Bitmap]);
                    for (int o = 0; o < 8; o++) {
                        OriginalRun run = CreatureAnimationResolver.RunFor(Rules, kind, o);
                        List<SpriteBMeshFace> faces = mesh.MeshFaces.Skip(run.Start).Take(run.Frames).OfType<SpriteBMeshFace>()
                            .Where(f => f.BitmapIndex < images.Images.Count).ToList();
                        if (faces.Count == 0) {
                            continue;
                        }
                        CreatureAnimationResolver.PackageRun pr = CreatureAnimationResolver.RunFor(p, kind, o);
                        Assert.Equal(faces.Count, pr.FrameIndices.Count);
                        for (int i = 0; i < faces.Count; i++) {
                            double own = OwnSize(faces[i], entry, images.Images[faces[i].BitmapIndex]);
                            double package = CreatureAnimationResolver.FrameWorldPerSheetPixel(p, pr.FrameIndices[i], p.PixelSize!.Value / p.Scale);
                            max = Math.Max(max, Math.Abs(package - own) / own);
                            frames++;
                        }
                    }
                }
                output.WriteLine($"{c.CreatureId,3} {id,-4} max deviation {max:P4} over {frames} frames");
                worst = Math.Max(worst, max);
            }
            output.WriteLine($"worst {worst:P4}");
            Assert.True(worst <= 0.05, $"a frame differs from the original by {worst:P2}");
        } finally {
            Directory.Delete(tmp, true);
        }
    }

    /// <summary>A twin drawn from other crossbow/wind-up/cast art than its set's first creature gets a package of its own,
    /// so `all` reproduces every creature (MOR 21/63 MOR4, OGR 35/37 OGR4, ROG 30 ROG4).</summary>
    [SkippableFact]
    public void TwinsWithTheirOwnArtGetTheirOwnPackage() {
        string? game = GameDir();
        Skip.If(game == null, "OriginalGame/ not found");
        var provider = new GeneralResourceProvider(game!);
        string tmp = TempDir();
        try {
            CreatureExporter.Export(provider, "all", tmp, rgba: false);
            int[] numbers = Directory.GetDirectories(Path.Combine(tmp, "Creatures")).Select(Path.GetFileName)
                .Where(n => n!.All(char.IsDigit)).Select(int.Parse!).OrderBy(n => n).ToArray();
            Assert.Equal(new[] { 21, 30, 35, 37, 63 }, numbers);
            foreach (int n in numbers) {
                (CreaturePackage p, IndexedImage sheet) = ReadPackage(Path.Combine(tmp, "Creatures", n.ToString()), n.ToString());
                Assert.True(AssertPlaysLikeTheOriginal(provider, p, sheet, n) > 0);
            }

            string mor = Path.Combine(tmp, "mor");
            CreatureExporter.Export(provider, "MOR", mor, rgba: false);   // SET mode writes the set's twins too
            Assert.Equal(new[] { "21", "63", "MOR" }, Directory.GetDirectories(Path.Combine(mor, "Creatures")).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
        } finally {
            Directory.Delete(tmp, true);
        }
    }

    /// <summary>A face in a run that is not a bitmap face fails naming the creature and tag instead of a silently
    /// shorter tag. The original's own gaps (a run cut short by the mesh's end, a bitmap the set lacks) are kept as the
    /// game draws them.</summary>
    [Fact]
    public void ARunWithANonBitmapFaceFailsNamingTheCreatureAndTag() {
        var faces = new List<MeshFaceRecord> {
            new SpriteBMeshFace { BitmapIndex = 0 }, new SpriteBMeshFace { BitmapIndex = 1 }, new SpriteAMeshFace(),
            new SpriteBMeshFace { BitmapIndex = 9 }, new SpriteBMeshFace { BitmapIndex = 1 },
        };
        Assert.Equal(2, CreatureExporter.RunFaces(faces, new OriginalRun(0, 2, false), 2, "Creature 7 idle_0").Count);
        Assert.Empty(CreatureExporter.RunFaces(faces, new OriginalRun(5, 2, false), 2, "Creature 7 idle_4"));
        Assert.Single(CreatureExporter.RunFaces(faces, new OriginalRun(3, 2, false), 2, "Creature 7 idle_3"));
        Assert.Single(CreatureExporter.RunFaces(faces, new OriginalRun(4, 3, false), 2, "Creature 7 idle_4"));
        foreach (OriginalRun run in new[] { new OriginalRun(1, 2, false), new OriginalRun(0, 3, false) }) {
            var e = Assert.Throws<InvalidDataException>(() => CreatureExporter.RunFaces(faces, run, 2, "Creature 7 idle_0"));
            Assert.Contains("Creature 7 idle_0", e.Message);
            Assert.Contains("SpriteAMeshFace", e.Message);
        }
    }

    /// <summary>Every creature number exports and reads back.</summary>
    [SkippableFact]
    public void EveryCreatureNumberExports() {
        string? game = GameDir();
        Skip.If(game == null, "OriginalGame/ not found");
        var provider = new GeneralResourceProvider(game!);
        string tmp = TempDir();
        try {
            CreatureBitmaps bitmaps;
            using (Stream s = provider.GetResourceStream("BNAMES.DAT")) {
                bitmaps = new BNamesExtractor().Extract("BNAMES.DAT", s);
            }
            int exported = 0;
            foreach (CreatureSprite c in bitmaps.Creatures.Where(c => c.SpriteKeys.Count > 0)) {
                string id = c.CreatureId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                IReadOnlyList<string> dirs;
                try {
                    dirs = CreatureExporter.Export(provider, id, tmp, rgba: false);
                } catch (ArgumentException) {
                    continue; // no COMBAT.TBL entry
                }
                ReadPackage(Assert.Single(dirs), id);
                exported++;
            }
            output.WriteLine($"{exported} creatures exported");
            Assert.Equal(43, exported);
        } finally {
            Directory.Delete(tmp, true);
        }
    }

    [SkippableFact]
    public void ExportAllWrites31Sets() {
        string? game = GameDir();
        Skip.If(game == null, "OriginalGame/ not found");
        var provider = new GeneralResourceProvider(game!);
        string tmp = TempDir();
        try {
            CreatureExporter.Export(provider, "all", tmp, rgba: false);
            string[] sets = Directory.GetDirectories(Path.Combine(tmp, "Creatures")).Select(Path.GetFileName)
                .Where(n => !n!.All(char.IsDigit)).OrderBy(s => s).ToArray()!;
            Assert.Equal(31, sets.Length);
            foreach (string set in sets) {
                Assert.Equal(new[] { "creature.json", set + ".json", set + ".png" }.OrderBy(s => s, StringComparer.Ordinal),
                    Directory.GetFiles(Path.Combine(tmp, "Creatures", set)).Select(Path.GetFileName).OrderBy(s => s, StringComparer.Ordinal));
                ReadPackage(Path.Combine(tmp, "Creatures", set), set);
            }
        } finally {
            Directory.Delete(tmp, true);
        }
    }

    [SkippableFact]
    public void ANumberInFullColourIsInItsOwnColourSet() {
        string? game = GameDir();
        Skip.If(game == null, "OriginalGame/ not found");
        var provider = new GeneralResourceProvider(game!);
        string tmp = TempDir();
        try {
            CreatureExporter.Export(provider, "29", tmp, rgba: true);   // GNT1, base colours
            CreatureExporter.Export(provider, "31", tmp, rgba: true);   // GNT1_CS4, the same drawings recoloured
            byte[] baseRgba = Rgba(Path.Combine(tmp, "Creatures", "29", "29.png"));
            byte[] twinRgba = Rgba(Path.Combine(tmp, "Creatures", "31", "31.png"));
            Assert.Equal(baseRgba.Length, twinRgba.Length);
            Assert.NotEqual(baseRgba, twinRgba);
            string dir = Path.Combine(tmp, "Creatures", "31");
            CreaturePackage p = CreaturePackageReader.Read("31", File.ReadAllText(Path.Combine(dir, "creature.json")),
                File.ReadAllText(Path.Combine(dir, "31.json")), null);
            Assert.NotNull(CreatureAnimationResolver.LowestFacing(p, CreatureAnimationKind.Swing));
        } finally {
            Directory.Delete(tmp, true);
        }
    }

    /// <summary>For every animation the creature has x octants 0..7: the package run is the original run (tag kind, mirror,
    /// frame count, the walk column for the idle), every frame's pixels are the original bitmap's at its anchor, its world
    /// size per original pixel is the face's own, and its ticks are the rule's. Returns the runs checked.</summary>
    private static int AssertPlaysLikeTheOriginal(GeneralResourceProvider provider, CreaturePackage p, IndexedImage sheet, int creatureNumber) {
        ZoneTableEntry entry = Table(provider).Entries.Single(e => e.Index == creatureNumber);
        CreatureSprite creature = Bitmaps(provider).Creatures.Single(c => c.CreatureId == creatureNumber);
        int runs = 0;
        foreach ((CreatureAnimationKind kind, AnimationRule rule) in Rules.Animations) {
            MeshRecord? mesh = entry.Dat.Lods[0].Meshes.FirstOrDefault(m => m.RuntimeFlagsIndex == rule.Slot);
            if (mesh == null) {
                Assert.Null(CreatureAnimationResolver.LowestFacing(p, kind));
                continue;
            }
            ImageSet set = Images(provider, creature.SpriteKeys[rule.Bitmap]);
            for (int o = 0; o < 8; o++) {
                OriginalRun run = CreatureAnimationResolver.RunFor(Rules, kind, o);
                List<SpriteBMeshFace> faces = mesh.MeshFaces.Skip(run.Start).Take(run.Frames).OfType<SpriteBMeshFace>()
                    .Where(f => f.BitmapIndex < set.Images.Count).ToList();
                if (faces.Count == 0) {
                    continue;   // the original has no picture here (e.g. SER's wind-up mesh stops at octant 2)
                }
                CreatureAnimationResolver.PackageRun pr = CreatureAnimationResolver.RunFor(p, kind, o);
                Assert.StartsWith(kind.ToString().ToLowerInvariant() + "_", pr.Tag);
                Assert.Equal(run.Mirrored, pr.Mirrored);
                Assert.Equal(faces.Count, pr.FrameIndices.Count);
                if (kind == CreatureAnimationKind.Idle) {
                    Assert.Equal(CreatureAnimationResolver.WalkColumn(Rules, o, out bool walkMirrored), run.Start);
                    Assert.Equal(walkMirrored, pr.Mirrored);
                }
                for (int i = 0; i < faces.Count; i++) {
                    BmImage image = set.Images[faces[i].BitmapIndex];
                    PackageFrame frame = p.Frames[pr.FrameIndices[i]];
                    AssertSamePicture(sheet, frame, image, faces[i], $"{creatureNumber} {pr.Tag}[{i}] for octant {o}");
                    Assert.Equal(OwnSize(faces[i], entry, image), frame.WorldPerOriginalPixel!.Value, 9);
                    foreach (int roll in Rolls) {
                        foreach (bool first in new[] { true, false }) {
                            bool f = first && i == 0;
                            Assert.Equal(CreatureAnimationResolver.FrameTicks(rule.Duration, roll, f),
                                CreatureAnimationResolver.PackageFrameTicks(p, pr, i, roll, f));
                        }
                    }
                }
                runs++;
            }
        }
        return runs;
    }

    private static double OwnSize(SpriteBMeshFace face, ZoneTableEntry entry, BmImage image) =>
        SpriteBMeshFace.WorldPerOriginalPixel(SpriteBMeshFace.WorldExtentFor(face.SizeScale, entry.Dat.Extent), image.Width, image.Height);

    // Every pixel of the sheet frame is the original bitmap's, placed so the face's anchor is the frame's anchor; outside it, 0.
    private static void AssertSamePicture(IndexedImage sheet, PackageFrame frame, BmImage image, SpriteBMeshFace face, string what) {
        int w = image.Width / AspectCorrection.VgaScaleX, h = image.Height / AspectCorrection.VgaScaleY;
        int left = frame.AnchorInFrame.X - face.AnchorX, top = frame.AnchorInFrame.Y - face.AnchorY;
        Assert.Equal(new SheetRect(0, 0, frame.SheetRect.W, frame.SheetRect.H), frame.SpriteSourceSize);
        Assert.True(left >= 0 && top >= 0 && left + w <= frame.SheetRect.W && top + h <= frame.SheetRect.H, $"{what}: the picture leaves its frame");
        bool columnMajor = image.Flags.HasFlag(ImageFlags.ReversedRowColumn);
        for (int y = 0; y < frame.SheetRect.H; y++) {
            for (int x = 0; x < frame.SheetRect.W; x++) {
                int ox = x - left, oy = y - top;
                int expected = 0;
                if (ox >= 0 && oy >= 0 && ox < w && oy < h) {
                    int cx = ox * AspectCorrection.VgaScaleX, cy = oy * AspectCorrection.VgaScaleY;
                    expected = image.BitMapData![columnMajor ? cx * image.Height + cy : cy * image.Width + cx];
                }
                int got = sheet.Indices[(frame.SheetRect.Y + y) * sheet.Width + frame.SheetRect.X + x];
                if (got != expected) {
                    Assert.Fail($"{what}: pixel ({x},{y}) is {got}, the original's is {expected}");
                }
            }
        }
    }

    private static string TwoFrameSheet() =>
        "{\"frames\":[" + string.Join(",", new[] { "GOB 0", "GOB 1" }.Select((n, i) =>
            $"{{\"filename\":\"{n}\",\"frame\":{{\"x\":{i * 10},\"y\":0,\"w\":10,\"h\":20}},\"trimmed\":false," +
            "\"spriteSourceSize\":{\"x\":0,\"y\":0,\"w\":10,\"h\":20},\"sourceSize\":{\"w\":10,\"h\":20},\"duration\":100}")) +
        "],\"meta\":{\"image\":\"s.png\",\"size\":{\"w\":20,\"h\":20},\"frameTags\":[{\"name\":\"idle_0\",\"from\":0,\"to\":1,\"direction\":\"forward\"}],\"slices\":[]}}";

    private static CreaturePackage ReadFromOriginal(string creatureJson, bool indexed = true) =>
        CreaturePackageReader.Read("GOB", creatureJson, TwoFrameSheet(),
            indexed ? new IndexedImage(20, 20, new byte[400], new (byte, byte, byte)[] { (0, 0, 0) }) : null);

    private const string OneRef = "\"FromOriginal\": {\"GOB 1\": {\"Image\": \"GOB1#12\", \"At\": [3, 4]}}";

    [Fact]
    public void FallbacksSilenceTheMissingAnimationWarning() {
        CreaturePackage p = ReadFromOriginal("{\"Scale\": 1, \"Fallbacks\": [\"Windup\"]}", indexed: false);
        Assert.DoesNotContain(p.Warnings, w => w.Contains("Windup"));
        Assert.Contains(p.Warnings, w => w.Contains("Cast has no tag"));
    }

    [Fact]
    public void FallbacksSilenceTheMissingFacingsWarning() {
        string sheet = TwoFrameSheet().Replace("\"idle_0\",\"from\":0,\"to\":1,\"direction\":\"forward\"}",
            "\"idle_0\",\"from\":0,\"to\":1,\"direction\":\"forward\"},{\"name\":\"crossbow_0\",\"from\":0,\"to\":1,\"direction\":\"forward\"}");
        Assert.DoesNotContain(CreaturePackageReader.Read("GOB", "{\"Scale\": 1, \"Fallbacks\": [\"crossbow\"]}", sheet, null).Warnings,
            w => w.Contains("Crossbow"));
        Assert.Contains(CreaturePackageReader.Read("GOB", "{\"Scale\": 1}", sheet, null).Warnings, w => w.Contains("Crossbow is missing some facings"));
    }

    [Fact]
    public void WithoutFallbacksBothWarningsStillFire() =>
        Assert.Contains(ReadFromOriginal("{\"Scale\": 1}", indexed: false).Warnings, w => w.Contains("Windup has no tag"));

    [Fact]
    public void AnUnknownFallbackNameWarnsOnce() {
        CreaturePackage p = ReadFromOriginal("{\"Scale\": 1, \"Fallbacks\": [\"dance\", \"Dance\"]}", indexed: false);
        Assert.Single(p.Warnings, w => w.Contains("Fallbacks") && w.Contains("'dance'"));
    }

    [SkippableFact]
    public void EveryExportedPackageReadsBackWithoutWarnings() {
        string? game = GameDir();
        Skip.If(game == null, "OriginalGame/ not found");
        string dir = TempDir();
        try {
            CreatureExporter.Export(new GeneralResourceProvider(game!), "all", dir, rgba: false);
            string[] ids = Directory.GetDirectories(Path.Combine(dir, "Creatures")).Select(d => Path.GetFileName(d)!).ToArray();
            Assert.NotEmpty(ids);
            foreach (string id in ids) {
                (CreaturePackage p, _) = ReadPackage(Path.Combine(dir, "Creatures", id), id);
                Assert.True(p.Warnings.Count == 0, $"{id}: {string.Join(" | ", p.Warnings)}");
            }
            Console.WriteLine($"packages read back warning-free: {ids.Length}");
        } finally {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void FromOriginalIsReadByFrameName() {
        CreaturePackage p = ReadFromOriginal("{\"Scale\": 1, " + OneRef + "}");
        Assert.Equal(new OriginalFrameRef("GOB1", 12, 3, 4), p.FromOriginal[1]);
        Assert.Single(p.FromOriginal);
    }

    [Fact]
    public void WithoutFromOriginalTheMapIsEmpty() =>
        Assert.Empty(ReadFromOriginal("{\"Scale\": 1}").FromOriginal);

    [Fact]
    public void FromOriginalInAFullColourPackageIsInvalid() {
        var e = Assert.Throws<InvalidDataException>(() => ReadFromOriginal("{\"Scale\": 1, " + OneRef + "}", indexed: false));
        Assert.Contains("GOB", e.Message);
    }

    [Fact]
    public void FromOriginalAtAnotherScaleIsInvalid() {
        var e = Assert.Throws<InvalidDataException>(() => ReadFromOriginal("{\"Scale\": 2, " + OneRef + "}"));
        Assert.Contains("GOB", e.Message);
    }

    [Fact]
    public void FromOriginalNamingNoFrameIsInvalid() {
        var e = Assert.Throws<InvalidDataException>(() => ReadFromOriginal(
            "{\"Scale\": 1, \"FromOriginal\": {\"GOB 9\": {\"Image\": \"GOB1#12\", \"At\": [3, 4]}}}"));
        Assert.Contains("GOB", e.Message);
    }

    [Fact]
    public void AnImageWithoutAnIndexIsInvalid() {
        var e = Assert.Throws<InvalidDataException>(() => ReadFromOriginal(
            "{\"Scale\": 1, \"FromOriginal\": {\"GOB 1\": {\"Image\": \"GOB1\", \"At\": [3, 4]}}}"));
        Assert.Contains("GOB", e.Message);
    }

    private static PackageIndexedSheet Composed(GeneralResourceProvider provider, string dir, string id) {
        (CreaturePackage p, _) = ReadPackage(dir, id);
        return CreaturePackageComposer.Compose(p,
            stem => { using Stream s = provider.GetResourceStream(stem + ".BMX"); return new BitmapExtractor().Extract(stem + ".BMX", s); },
            n => { using Stream s = provider.GetResourceStream($"CS{n}.DAT"); return CreatureColorSet.ReadLut(s); });
    }

    [SkippableFact]
    public void AByReferenceGoblinComposesToTheFullExport() {
        string? game = GameDir();
        Skip.If(game == null, "OriginalGame/ not found");
        var provider = new GeneralResourceProvider(game!);
        string full = TempDir(), refd = TempDir();
        try {
            CreatureExporter.Export(provider, "GOB", full, rgba: false);
            CreatureExporter.Export(provider, "GOB", refd, rgba: false, byReference: true);
            (CreaturePackage fullPackage, IndexedImage fullSheet) = ReadPackage(Path.Combine(full, "Creatures", "GOB"), "GOB");
            (CreaturePackage refPackage, _) = ReadPackage(Path.Combine(refd, "Creatures", "GOB"), "GOB");
            Assert.Equal(fullPackage.Frames.Count, refPackage.FromOriginal.Count);
            Assert.Equal(fullPackage.Frames.Select(f => f.WorldPerOriginalPixel), refPackage.Frames.Select(f => f.WorldPerOriginalPixel));
            Assert.Equal(fullSheet.Indices, Composed(provider, Path.Combine(refd, "Creatures", "GOB"), "GOB").Indices);
        } finally {
            Directory.Delete(full, true);
            Directory.Delete(refd, true);
        }
    }

    [SkippableFact]
    public void AByReferenceTwinWithItsOwnColoursComposesToTheFullExport() {
        string? game = GameDir();
        Skip.If(game == null, "OriginalGame/ not found");
        var provider = new GeneralResourceProvider(game!);
        string full = TempDir(), refd = TempDir();
        try {
            // Creature 21 is MOR4_CS2; the indexed export is in base colours (the game recolours indexed packages at draw time).
            CreatureExporter.Export(provider, "21", full, rgba: false);
            CreatureExporter.Export(provider, "21", refd, rgba: false, byReference: true);
            (CreaturePackage p, _) = ReadPackage(Path.Combine(refd, "Creatures", "21"), "21");
            Assert.All(p.FromOriginal.Values, r => Assert.DoesNotContain("_CS", r.SpriteKey, StringComparison.OrdinalIgnoreCase));
            (_, IndexedImage fullSheet) = ReadPackage(Path.Combine(full, "Creatures", "21"), "21");
            Assert.Equal(fullSheet.Indices, Composed(provider, Path.Combine(refd, "Creatures", "21"), "21").Indices);
        } finally {
            Directory.Delete(full, true);
            Directory.Delete(refd, true);
        }
    }

    [SkippableFact]
    public void AByReferenceSheetHoldsNoOriginalPixel() {
        string? game = GameDir();
        Skip.If(game == null, "OriginalGame/ not found");
        string tmp = TempDir();
        try {
            CreatureExporter.Export(new GeneralResourceProvider(game!), "GOB", tmp, rgba: false, byReference: true);
            (_, IndexedImage sheet) = ReadPackage(Path.Combine(tmp, "Creatures", "GOB"), "GOB");
            Assert.All(sheet.Indices, i => Assert.Equal(0, i));
        } finally {
            Directory.Delete(tmp, true);
        }
    }

    private static (CreaturePackage, IndexedImage) ReadPackage(string dir, string id) {
        byte[] png = File.ReadAllBytes(Path.Combine(dir, id + ".png"));
        Assert.True(IndexedPng.TryRead(png, out IndexedImage image), $"{id}.png is not an indexed PNG");
        string json = File.ReadAllText(Path.Combine(dir, id + ".json"));
        Assert.Equal(id + ".png", AsepriteReader.Read(json).Image);
        return (CreaturePackageReader.Read(id, File.ReadAllText(Path.Combine(dir, "creature.json")), json, image, png), image);
    }

    private static byte[] Rgba(string path) {
        byte[] png = File.ReadAllBytes(path);
        Assert.Equal(6, png[8 + 8 + 9]);
        var idat = new MemoryStream();
        for (int pos = 8; pos < png.Length;) {
            int len = (png[pos] << 24) | (png[pos + 1] << 16) | (png[pos + 2] << 8) | png[pos + 3];
            if (System.Text.Encoding.ASCII.GetString(png, pos + 4, 4) == "IDAT") {
                idat.Write(png, pos + 8, len);
            }
            pos += 12 + len;
        }
        idat.Position = 0;
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(idat, CompressionMode.Decompress)) {
            z.CopyTo(raw);
        }
        return raw.ToArray();
    }

    private static (byte R, byte G, byte B)[] Z01(GeneralResourceProvider provider) {
        using Stream s = provider.GetResourceStream("Z01.PAL");
        return new PaletteExtractor().Extract("Z01.PAL", s).Colors.Select(c => (c.R, c.G, c.B)).ToArray();
    }

    private static ZoneTable Table(GeneralResourceProvider provider) {
        using Stream s = provider.GetResourceStream("COMBAT.TBL");
        return new ZoneTableExtractor().Extract("COMBAT.TBL", s);
    }

    private static CreatureBitmaps Bitmaps(GeneralResourceProvider provider) {
        using Stream s = provider.GetResourceStream("BNAMES.DAT");
        return new BNamesExtractor().Extract("BNAMES.DAT", s);
    }

    // The drawing set in base colours (what an indexed export holds).
    private static ImageSet Images(GeneralResourceProvider provider, string key) {
        string stem = CreatureColorSet.ParseVariantKey(key).baseStem;
        using Stream s = provider.GetResourceStream(stem + ".BMX");
        return new BitmapExtractor().Extract(stem + ".BMX", s);
    }

    private static string TempDir() {
        string dir = Path.Combine(Path.GetTempPath(), "export-creature-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string? GameDir() {
        for (string? dir = AppContext.BaseDirectory; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir)) {
            string candidate = Path.Combine(dir, "OriginalGame");
            if (File.Exists(Path.Combine(candidate, "COMBAT.TBL"))) {
                return candidate;
            }
        }
        return null;
    }
}
