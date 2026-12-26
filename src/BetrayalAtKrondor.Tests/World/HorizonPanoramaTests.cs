namespace BetrayalAtKrondor.Tests.World;

using GameData.Resources.Image;
using GameData.Resources.World;
using ResourceExtraction.Extractors;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

public class HorizonPanoramaTests {
    // Panel sizes are the canonical texture's: 256x29 VGA px extracted at 5x6 = 1280x174 (TASK-764).
    [Fact]
    public void FacingNorthTheLeftEdgeIsThreePanelsIn() {
        // yaw 0: uQuad = (-1 >> 14) & 3 = 3, uScroll = 0 -> panel 3 at x 0 (drawHorizonSkyAndGround @0x460c7).
        Assert.Equal((768 + 13) / 1024.0, HorizonPanorama.LeftEdgeRingFraction(0, 1280), 6);
    }

    [Fact]
    public void TurningScrollsOnePixelPerSixtyFourYawUnits() {
        // yaw 0x4000 (a quarter turn): Y = 256 -> uQuad 2, uScroll 0 -> panel 2 at x 0.
        Assert.Equal((512 + 13) / 1024.0, HorizonPanorama.LeftEdgeRingFraction(0x4000, 1280), 6);
        Assert.Equal((768 - 1 + 13) / 1024.0, HorizonPanorama.LeftEdgeRingFraction(64, 1280), 6);
    }

    [Fact]
    public void NativeSize_ViewportShows294OfTheRingAnd29RowsOf101() {
        Assert.Equal(294 / 1024.0, HorizonPanorama.VisibleRingFraction(1280), 6);
        Assert.Equal(29 / 101.0, HorizonPanorama.HeightFraction(174), 6);
    }

    [Fact]
    public void TheOriginalsYawRunsAntiClockwise() {
        // c296 (zone 3) faces E with saved yaw 49152, and a right turn subtracts 4096 (bak-drive pos).
        // A clockwise heading in degrees therefore maps to -degrees (TASK-763).
        Assert.Equal(0, HorizonPanorama.YawFromClockwiseDegrees(0));
        Assert.Equal(49152, HorizonPanorama.YawFromClockwiseDegrees(90));
        Assert.Equal(13 / 1024.0, HorizonPanorama.LeftEdgeRingFraction(HorizonPanorama.YawFromClockwiseDegrees(90), 1280), 6);
    }

    /// <summary>Every zone's panels: the whole glow above the hills is sky, not only the flat pen on top
    /// (which left a hard-edged band across the Enhanced sky), and no peak is, however high it reaches.</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    public void SkyMask_TakesTheWholeGlowAndLeavesTheHills(int zone) {
        string? dir = GameDir();
        if (dir == null) return;
        using FileStream file = File.OpenRead(Path.Combine(dir, $"Z{zone:00}H.BMX"));
        List<BmImage> panels = new BitmapExtractor().Extract($"Z{zone:00}H.BMX", file).Images;
        const int w = 1024, h = 29, tall = 6;                     // every fifth texture column, all the rows
        var pens = new uint[w * h * tall];
        for (int y = 0; y < h * tall; y++) {
            for (int x = 0; x < w; x++) {
                pens[(h * tall - 1 - y) * w + x] = panels[x / 256].BitMapData![y * 1280 + x % 256 * 5];
            }
        }

        bool[] sky = HorizonPanorama.SkyMask(pens, w, h * tall);

        uint Pen(int x, int row) => pens[(h * tall - 1 - row * tall) * w + x];
        bool Sky(int x, int row) => sky[(h * tall - 1 - row * tall) * w + x];
        uint top = Pen(0, 0);
        var glow = new HashSet<uint>();
        for (int row = 0; row < h; row++) {
            uint[] marked = Enumerable.Range(0, w).Where(x => Sky(x, row)).Select(x => Pen(x, row)).Distinct().ToArray();
            Assert.True(marked.Length <= 1, $"row {row}: sky in {marked.Length} pens");
            glow.UnionWith(marked);
            if (row < 15) Assert.All(Enumerable.Range(0, w).Where(x => Sky(x, row)), x => Assert.Equal(top, Pen(x, row)));
            if (row is 15 or 16) Assert.True(marked.Length == 1 && marked[0] != top, $"row {row}: the glow starts here");
        }
        Assert.True(glow.Count >= 5, $"the glow's pens: {glow.Count}");
        Assert.DoesNotContain(true, Enumerable.Range(0, w).Select(x => Sky(x, h - 1)));
    }

    private static string? GameDir() {
        for (string? d = System.AppContext.BaseDirectory; !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d)) {
            if (File.Exists(Path.Combine(d, "OriginalGame", "Z01H.BMX"))) return Path.Combine(d, "OriginalGame");
        }
        return null;
    }
}
