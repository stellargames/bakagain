namespace BetrayalAtKrondor.Tests.Animation;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameData.Resources.Animation;
using GameData.Resources.Combat;
using ResourceExtraction.Aseprite;
using Xunit;
using PackageRun = GameData.Resources.Animation.CreatureAnimationResolver.PackageRun;

public class CreaturePackageTests {
    private const string Creature = "{\"Scale\": 1}";

    /// <summary>A synthetic Aseprite array-layout sheet: <paramref name="frames"/> untrimmed 10x20 frames in a row,
    /// one tag of <paramref name="framesPerTag"/> frames per name, in order.</summary>
    private static string Sheet(int framesPerTag, string[] tags, int durationMs = 100, string tagData = "", string slices = "") {
        int n = framesPerTag * tags.Length;
        string frames = string.Join(",", Enumerable.Range(0, n).Select(i =>
            $"{{\"filename\":\"f{i}\",\"frame\":{{\"x\":{i * 10},\"y\":0,\"w\":10,\"h\":20}},\"trimmed\":false," +
            $"\"spriteSourceSize\":{{\"x\":0,\"y\":0,\"w\":10,\"h\":20}},\"sourceSize\":{{\"w\":10,\"h\":20}},\"duration\":{durationMs}}}"));
        string tagJson = string.Join(",", tags.Select((t, i) =>
            $"{{\"name\":\"{t}\",\"from\":{i * framesPerTag},\"to\":{i * framesPerTag + framesPerTag - 1},\"direction\":\"pingpong\"{tagData}}}"));
        return $"{{\"frames\":[{frames}],\"meta\":{{\"image\":\"s.png\",\"size\":{{\"w\":{n * 10},\"h\":20}}," +
               $"\"frameTags\":[{tagJson}],\"slices\":[{slices}]}}}}";
    }

    private static CreaturePackage Read(string sheet, string creature = Creature) =>
        CreaturePackageReader.Read("GNT", creature, sheet, null);

    [Fact]
    public void DrawnBoundsIsTheDrawnPartOfTheFrameNotItsCanvas() {
        // 10x6 sheet; frame 0 is the rect (2,1,6,4), with pens drawn at frame pixels (1,2)..(3,3) only.
        var indices = new byte[10 * 6];
        indices[3 * 10 + 3] = 5;   // frame (1,2)
        indices[4 * 10 + 5] = 7;   // frame (3,3)
        indices[0 * 10 + 9] = 9;   // outside the frame: not counted
        var frame = new PackageFrame(new SheetRect(2, 1, 6, 4), new SheetRect(0, 0, 6, 4), new SheetSize(6, 4), (3, 4), 1);
        var p = new CreaturePackage("T") {
            Frames = new[] { frame, frame with { SheetRect = new SheetRect(0, 5, 2, 1) } },
            IndexedSheet = new PackageIndexedSheet(10, 6, indices, new (byte, byte, byte)[256]),
        };
        Assert.Equal(new SheetRect(1, 2, 3, 2), p.DrawnBounds(0));
        Assert.Null(p.DrawnBounds(1));   // an empty frame
        Assert.Null(new CreaturePackage("U") { Frames = new[] { frame } }.DrawnBounds(0));   // not indexed
    }

    [Fact]
    public void FiveFacingsMirrorLikeTheOriginal() {
        CreaturePackage p = Read(Sheet(3, new[] { "idle_0", "idle_1", "idle_2", "idle_3", "idle_4" }));
        string[] tags = { "idle_0", "idle_1", "idle_2", "idle_3", "idle_4", "idle_3", "idle_2", "idle_1" };
        for (int o = 0; o < 8; o++) {
            var run = CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Idle, o);
            Assert.Equal(tags[o], run.Tag);
            Assert.Equal(o >= 5, run.Mirrored);
        }
        var six = CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Idle, 6);
        Assert.Equal(new[] { 6, 7, 8 }, six.FrameIndices);
        Assert.Equal(PlayDirection.PingPong, six.Direction);
        Assert.DoesNotContain(p.Warnings, w => w.Contains("Idle"));
    }

    [Fact]
    public void ThreeFacingsBehaveLikeTheThreeRule() {
        CreaturePackage p = Read(Sheet(2, new[] { "idle_0", "idle_2", "idle_4", "swing_0", "swing_2", "swing_4" }));
        string[] tags = { "swing_0", "swing_0", "swing_2", "swing_2", "swing_4", "swing_4", "swing_2", "swing_2" };
        bool[] mirrored = { false, false, false, false, false, false, true, true };
        for (int o = 0; o < 8; o++) {
            var run = CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Swing, o);
            Assert.Equal(tags[o], run.Tag);
            Assert.Equal(mirrored[o], run.Mirrored);
        }
        // Octant -1 counts as 0.
        Assert.Equal("swing_0", CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Swing, -1).Tag);
    }

    [Fact]
    public void EightFacingsMirrorNothing() {
        CreaturePackage p = Read(Sheet(1, Enumerable.Range(0, 8).Select(o => $"idle_{o}").ToArray()));
        for (int o = 0; o < 8; o++) {
            var run = CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Idle, o);
            Assert.Equal($"idle_{o}", run.Tag);
            Assert.False(run.Mirrored);
            Assert.Equal(new[] { o }, run.FrameIndices);
        }
    }

    [Fact]
    public void AMissingAnimationFallsBackToIdle() {
        CreaturePackage p = Read(Sheet(3, new[] { "idle_0", "idle_1", "idle_2", "idle_3", "idle_4", "Swing_0" }));
        // Swing_0 exists (tag names match the kind case-insensitively): octant 2 plays it unmirrored, not the idle.
        Assert.Equal("swing_0", CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Swing, 0).Tag);
        var run = CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Swing, 2);
        Assert.Equal("swing_0", run.Tag);
        Assert.False(run.Mirrored);
        // Death has no tag at all: the idle, by the same facing steps.
        var death = CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Death, 6);
        Assert.Equal("idle_2", death.Tag);
        Assert.True(death.Mirrored);
        // One warning per animation that falls back, not per octant.
        Assert.Single(p.Warnings, w => w.Contains("Swing"));
        Assert.Single(p.Warnings, w => w.Contains("Death"));
        Assert.Equal(Enum.GetValues(typeof(CreatureAnimationKind)).Length - 1, p.Warnings.Count);
    }

    [Fact]
    public void APackageWithoutIdleIsInvalid() {
        Assert.Throws<InvalidDataException>(() => Read(Sheet(1, new[] { "swing_0", "swing_2", "swing_4" })));
    }

    [Fact]
    public void ASheetWithoutFramesIsInvalidEvenWithTags() {
        // AsepriteReader cannot range-check tags against an empty frame list; the package reader must.
        const string empty = "{\"frames\":[],\"meta\":{\"frameTags\":[{\"name\":\"idle_0\",\"from\":0,\"to\":0}]}}";
        Assert.Throws<InvalidDataException>(() => Read(empty));
    }

    /// <summary>The sprite asks for its run and play order every rendered frame: after the first ask, neither allocates.</summary>
    [Fact]
    public void ARunAndItsPlayOrderAreResolvedOncePerPackage() {
        CreaturePackage p = Read(Sheet(3, new[] { "idle_0", "idle_1", "idle_2", "idle_3", "idle_4", "death_0" }));
        void Ask() {
            for (int o = -1; o < 8; o++) {
                CreatureAnimationResolver.PlayOrder(CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Idle, o));
                CreatureAnimationResolver.PlayOrder(CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Death, o));
                CreatureAnimationResolver.WalkStepsPerCell(p, o);
            }
        }
        Ask();
        Assert.Same(CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Idle, 6), CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Idle, 6));
        long before = GC.GetAllocatedBytesForCurrentThread();
        Ask();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void OneIdleFacingPlaysInEveryOctantUnmirrored() {
        CreaturePackage p = Read(Sheet(2, new[] { "idle_0" }));
        for (int o = 0; o < 8; o++) {
            var run = CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Idle, o);
            Assert.Equal("idle_0", run.Tag);
            Assert.False(run.Mirrored);
        }
        Assert.Single(p.Warnings, w => w.Contains("Idle"));
    }

    [Fact]
    public void OneSwingFacingCoversEveryOctant() {
        CreaturePackage p = Read(Sheet(1, new[] { "idle_0", "idle_2", "idle_4", "swing_2" }));
        for (int o = 0; o < 8; o++) {
            var run = CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Swing, o);
            Assert.Equal("swing_2", run.Tag);
            Assert.Equal(o == 6 || o == 7, run.Mirrored); // 6 and 7 still mirror swing_2 by the even rule
        }
        Assert.Single(p.Warnings, w => w.Contains("Swing"));
    }

    private static int[] Steps(CreaturePackage p, int count) {
        var run = CreatureAnimationResolver.RunFor(p, CreatureAnimationKind.Idle, 0);
        return Enumerable.Range(0, count).Select(i => CreatureAnimationResolver.PackageFrameTicks(p, run, i, 0, i == 0)).ToArray();
    }

    [Fact]
    public void TagDataReplacesOnlyWhatItNames() {
        // Frames last 300 ms = 5 ticks; first 420 ms = 7; random [480,900] with roll 0 = 8.
        string[] idle = { "idle_0", "idle_2", "idle_4" };
        Assert.Equal(new[] { 7, 5, 5 }, Steps(Read(Sheet(3, idle, 300, ",\"data\":\"{\\\"first\\\":420}\"")), 3));
        Assert.Equal(new[] { 8, 8, 8 }, Steps(Read(Sheet(3, idle, 300, ",\"data\":\"{\\\"random\\\":[480,900]}\"")), 3));
        Assert.Equal(new[] { 7, 8, 8 }, Steps(Read(Sheet(3, idle, 300, ",\"data\":\"{\\\"random\\\":[480,900],\\\"first\\\":420}\"")), 3));
        Assert.Equal(new[] { 5, 5, 5 }, Steps(Read(Sheet(3, idle, 300)), 3));
    }

    [Fact]
    public void TheAnchorFallsBackFromSliceToCreatureJsonToBottomCentre() {
        // Slice keys on frames 1 (pivot) and 3 (no pivot): frame 0 has no key yet, frame 2 uses frame 1's key.
        string slice = "{\"name\":\"Anchor\",\"keys\":[" +
                       "{\"frame\":1,\"bounds\":{\"x\":2,\"y\":3,\"w\":4,\"h\":5},\"pivot\":{\"x\":1,\"y\":4}}," +
                       "{\"frame\":3,\"bounds\":{\"x\":2,\"y\":2,\"w\":6,\"h\":10}}]}";
        string sheet = Sheet(1, new[] { "idle_0", "idle_2", "idle_4", "swing_0" }, slices: slice);

        CreaturePackage withJson = Read(sheet, "{\"scale\": 2, \"anchor\": [7, 18]}");
        Assert.Equal((7, 18), withJson.Frames[0].AnchorInFrame);
        Assert.Equal((3, 7), withJson.Frames[1].AnchorInFrame);
        Assert.Equal((3, 7), withJson.Frames[2].AnchorInFrame);
        Assert.Equal((5, 12), withJson.Frames[3].AnchorInFrame);
        Assert.Equal((7, 18), withJson.Anchor);
        Assert.Equal(2f, withJson.Scale);

        CreaturePackage bare = Read(sheet);
        Assert.Equal((5, 20), bare.Frames[0].AnchorInFrame);
        Assert.Null(bare.Anchor);
    }

    [Fact]
    public void ATrimmedFrameKeepsItsAnchorInUntrimmedCoordinates() {
        string sheet = "{\"frames\":{\"a\":{\"frame\":{\"x\":0,\"y\":0,\"w\":4,\"h\":6},\"trimmed\":true," +
                       "\"spriteSourceSize\":{\"x\":3,\"y\":14,\"w\":4,\"h\":6},\"sourceSize\":{\"w\":10,\"h\":20},\"duration\":60}}," +
                       "\"meta\":{\"frameTags\":[{\"name\":\"idle_0\",\"from\":0,\"to\":0,\"direction\":\"forward\"}," +
                       "{\"name\":\"idle_2\",\"from\":0,\"to\":0},{\"name\":\"idle_4\",\"from\":0,\"to\":0}]}}";
        PackageFrame f = Read(sheet).Frames[0];
        Assert.Equal(new SheetRect(0, 0, 4, 6), f.SheetRect);
        Assert.Equal(new SheetRect(3, 14, 4, 6), f.SpriteSourceSize);
        Assert.Equal(new SheetSize(10, 20), f.SourceSize);
        Assert.Equal((5, 20), f.AnchorInFrame);
    }

    [Fact]
    public void DurationsScaleWithCombatSpeed() {
        foreach (int ms in new[] { 30, 60, 89, 90, 100, 420, 1000 }) {
            CreaturePackage p = Read(Sheet(1, new[] { "idle_0", "idle_2", "idle_4" }, durationMs: ms));
            int original = CreatureAnimationResolver.FrameTicks(new AnimationDuration { Ms = ms }, 0, false);
            Assert.Equal(original, p.Frames[0].Ticks);
            // The combat speed scales the arena-frame clock, so the same ticks last the same at every speed.
            foreach (CombatSpeed speed in Enum.GetValues(typeof(CombatSpeed))) {
                Assert.Equal(original / ArenaFrame.Rate(speed), p.Frames[0].Ticks / ArenaFrame.Rate(speed));
            }
        }
    }

    [Fact]
    public void FiveIdleFramesWalkSixStepsPerCell() {
        Assert.Equal(6, CreatureAnimationResolver.WalkStepsPerCell(Read(Sheet(5, new[] { "idle_0", "idle_2", "idle_4" })), 3));
        Assert.Equal(3, CreatureAnimationResolver.WalkStepsPerCell(Read(Sheet(3, new[] { "idle_0", "idle_2", "idle_4" })), 0));
        Assert.Equal(1, CreatureAnimationResolver.WalkStepsPerCell(Read(Sheet(1, new[] { "idle_0", "idle_2", "idle_4" })), 0));
    }

    [Fact]
    public void TheIdleRandomRangeAndFirstComeFromTagData() {
        string data = ",\"data\":\"{\\\"Random\\\":[480,900],\\\"first\\\":420}\"";
        CreaturePackage p = Read(Sheet(3, new[] { "idle_0", "idle_2", "idle_4" }, tagData: data));
        AnimationDuration d = p.Tags["idle_2"].Random!;
        Assert.Equal(480, d.Min);
        Assert.Equal(900, d.Max);
        Assert.Equal(420, d.First);
        Assert.Equal(7, CreatureAnimationResolver.FrameTicks(d, 0, true));
        Assert.Equal(8, CreatureAnimationResolver.FrameTicks(d, 0, false));
        Assert.DoesNotContain(p.Warnings, w => w.Contains("user data"));

        CreaturePackage bad = Read(Sheet(1, new[] { "idle_0", "idle_2", "idle_4" }, tagData: ",\"data\":\"not json\""));
        Assert.Null(bad.Tags["idle_0"].Random);
        Assert.Equal(3, bad.Warnings.Count(w => w.Contains("user data")));
    }

    [Fact]
    public void CreatureJsonNeedsAPositiveScale() {
        string sheet = Sheet(1, new[] { "idle_0", "idle_2", "idle_4" });
        Assert.Throws<InvalidDataException>(() => Read(sheet, "{}"));
        Assert.Throws<InvalidDataException>(() => Read(sheet, "{\"Scale\": 0}"));
        Assert.Throws<InvalidDataException>(() => Read(sheet, "not json"));
        Assert.Equal(1.5, Read(sheet, "{\"Scale\": 4, \"PixelSize\": 1.5}").PixelSize);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    [InlineData("1e400")]
    public void ANonPositivePixelSizeIsInvalidAndNamesTheField(string pixelSize) {
        string sheet = Sheet(1, new[] { "idle_0", "idle_2", "idle_4" });
        var e = Assert.Throws<InvalidDataException>(() => Read(sheet, $"{{\"Scale\": 1, \"PixelSize\": {pixelSize}}}"));
        Assert.Contains("PixelSize", e.Message);
    }

    [Fact]
    public void AnIndexedSheetIsCarriedAsPlainArrays() {
        var indices = new byte[30 * 20];
        indices[1] = 5;
        var image = new ResourceExtraction.Imaging.IndexedImage(30, 20, indices, new (byte, byte, byte)[] { (0, 0, 0), (1, 2, 3) });
        CreaturePackage p = CreaturePackageReader.Read("31", Creature, Sheet(1, new[] { "idle_0", "idle_2", "idle_4" }), image);
        Assert.True(p.Indexed);
        Assert.Equal(indices, p.IndexedSheet!.Indices);
        Assert.Equal((1, 2, 3), p.IndexedSheet.Palette[1]);
        Assert.False(Read(Sheet(1, new[] { "idle_0", "idle_2", "idle_4" })).Indexed);
    }
    /// <summary>A sheet JSON from another export than its PNG: a frame past the image is refused, indexed or not.</summary>
    [Fact]
    public void AFrameLeavingTheSheetImageIsInvalid() {
        string sheet = Sheet(1, new[] { "idle_0", "idle_2", "idle_4" }); // 30x20
        var small = new ResourceExtraction.Imaging.IndexedImage(29, 20, new byte[29 * 20], new (byte, byte, byte)[] { (0, 0, 0) });
        var e = Assert.Throws<InvalidDataException>(() => CreaturePackageReader.Read("31", Creature, sheet, small));
        Assert.Contains("f2", e.Message);
        byte[] png = ResourceExtraction.Imaging.PngEncoder.Rgba(30, 19, new byte[30 * 19 * 4]);
        Assert.Throws<InvalidDataException>(() => CreaturePackageReader.Read("31", Creature, sheet, null, png));
        CreaturePackageReader.Read("31", Creature, sheet, null, ResourceExtraction.Imaging.PngEncoder.Rgba(30, 20, new byte[30 * 20 * 4])); // control
    }

    /// <summary>A one-shot run (attack, death) plays its frames in its tag's direction and ends on the last shown.</summary>
    [Fact]
    public void AOneShotRunPlaysInItsTagsDirection() {
        PackageRun Run(PlayDirection d) => new("swing_0", new[] { 10, 11, 12 }, false, d);
        Assert.Equal(new[] { 0, 1, 2 }, CreatureAnimationResolver.PlayOrder(Run(PlayDirection.Forward)));
        Assert.Equal(new[] { 2, 1, 0 }, CreatureAnimationResolver.PlayOrder(Run(PlayDirection.Reverse)));
        Assert.Equal(new[] { 0, 1, 2, 1, 0 }, CreatureAnimationResolver.PlayOrder(Run(PlayDirection.PingPong)));
        Assert.Equal(new[] { 0 }, CreatureAnimationResolver.PlayOrder(new PackageRun("death_0", new[] { 4 }, false, PlayDirection.PingPong)));
    }

    /// <summary>The idle (and the walk) loops: forward wraps, reverse wraps backwards, ping-pong bounces like the
    /// original's 0,1,2,1,0 gait.</summary>
    [Theory]
    [InlineData(PlayDirection.Forward, 4, new[] { 1, 2, 3, 0, 1 })]
    [InlineData(PlayDirection.Reverse, 4, new[] { 2, 1, 0, 3, 2 })]
    [InlineData(PlayDirection.PingPong, 3, new[] { 1, 2, 1, 0, 1 })]
    [InlineData(PlayDirection.PingPong, 5, new[] { 1, 2, 3, 4, 3 })]
    [InlineData(PlayDirection.PingPong, 1, new[] { 0, 0, 0, 0, 0 })]
    public void TheIdleLoopsInItsTagsDirection(PlayDirection direction, int count, int[] shown) {
        int frame = 0;
        bool advancing = true;
        var seen = new List<int>();
        for (int i = 0; i < shown.Length; i++) {
            CreatureAnimationResolver.AdvanceLoop(ref frame, ref advancing, count, direction);
            seen.Add(CreatureAnimationResolver.LoopShown(frame, count, direction));
        }
        Assert.Equal(shown, seen);
    }

    /// <summary>World size: creature.json's pixel size wins, else the median over the original frames; both are per
    /// ORIGINAL pixel, so a finer sheet's pixel is smaller by its scale.</summary>
    [Fact]
    public void ASheetPixelIsTheMedianOriginalPixelOverTheScale() {
        string sheet = Sheet(1, new[] { "idle_0", "idle_2", "idle_4" });
        Assert.Equal(2.0, CreatureAnimationResolver.WorldPerSheetPixel(Read(sheet), new[] { 1.9, 2.0, 2.5 }));
        Assert.Equal(0.5, CreatureAnimationResolver.WorldPerSheetPixel(Read(sheet, "{\"Scale\": 4}"), new[] { 1.9, 2.0, 2.5 }));
        Assert.Equal(0.375, CreatureAnimationResolver.WorldPerSheetPixel(Read(sheet, "{\"Scale\": 4, \"PixelSize\": 1.5}"), new[] { 2.0 }));
        Assert.Null(CreatureAnimationResolver.WorldPerSheetPixel(Read(sheet), new double[0]));
    }

    /// <summary>creature.json's FrameSizes (by frame name) gives a frame its own world size per original pixel; it wins
    /// over PixelSize and the median for that frame only, over the scale like them.</summary>
    [Fact]
    public void AFrameSizeWinsForItsFrameOnly() {
        string sheet = Sheet(1, new[] { "idle_0", "idle_2", "idle_4" });
        CreaturePackage p = Read(sheet, "{\"Scale\": 2, \"PixelSize\": 6, \"FrameSizes\": {\"f1\": 5.5}}");
        Assert.Null(p.Frames[0].WorldPerOriginalPixel);
        Assert.Equal(5.5, p.Frames[1].WorldPerOriginalPixel);
        Assert.Empty(p.Warnings.Where(w => w.Contains("FrameSizes")));
        double package = CreatureAnimationResolver.WorldPerSheetPixel(p, new[] { 1.0 })!.Value;
        Assert.Equal(3.0, package);
        Assert.Equal(3.0, CreatureAnimationResolver.FrameWorldPerSheetPixel(p, 0, package));
        Assert.Equal(2.75, CreatureAnimationResolver.FrameWorldPerSheetPixel(p, 1, package));
    }

    [Fact]
    public void AFrameSizeForNoFrameWarnsAndANonPositiveOneIsInvalid() {
        string sheet = Sheet(1, new[] { "idle_0", "idle_2", "idle_4" });
        CreaturePackage p = Read(sheet, "{\"Scale\": 1, \"FrameSizes\": {\"f0\": 2, \"nope\": 3, \"gone\": 4}}");
        Assert.Equal(2.0, p.Frames[0].WorldPerOriginalPixel);
        Assert.Single(p.Warnings.Where(w => w.Contains("FrameSizes") && w.Contains("nope") && w.Contains("gone")));
        Assert.Throws<InvalidDataException>(() => Read(sheet, "{\"Scale\": 1, \"FrameSizes\": {\"f0\": 0}}"));
        Assert.Throws<InvalidDataException>(() => Read(sheet, "{\"Scale\": 1, \"FrameSizes\": {\"f0\": -1.5}}"));
        Assert.Throws<InvalidDataException>(() => Read(sheet, "{\"Scale\": 1, \"FrameSizes\": [1, 2]}"));
    }
}
