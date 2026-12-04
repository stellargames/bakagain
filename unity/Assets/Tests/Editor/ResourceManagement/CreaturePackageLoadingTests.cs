namespace BakAgain.Tests.Editor.ResourceManagement {
    using BakAgain.Combat;
    using BakAgain.ResourceManagement;
    using BakAgain.Tests.Editor.Core.Fixtures;
    using BakAgain.Tests.TestSupport;
    using BakAgain.World;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using GameData.Resources.Creature;
    using GameData.Resources.Palette;
    using NUnit.Framework;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using UnityEngine;
    using UnityEngine.ResourceManagement.ResourceLocations;
    using Color = UnityEngine.Color;

    /// <summary>
    /// Creature packages (TASK-1166, layer 2) load through the resource system as <c>&lt;ID&gt;.CREATURE</c>:
    /// <c>Creatures/&lt;n&gt;/</c> for one creature number, else <c>Creatures/&lt;SET&gt;/</c> for every creature drawn
    /// from that drawing set. The real locator and the real provider step, as in
    /// <see cref="CreatureAnimationOverrideTests"/>; the packages are synthetic (a 2x1 sheet made here).
    /// </summary>
    [BakAgain.Tests.TestSupport.CheckExpectedLog]
    public class CreaturePackageLoadingTests {
        private TempOverrideDirectory _overrides;
        private ExpectedLog.Capture _packageNotes;
        private OverrideBackedProvider _provider;
        private GameObject _owner;

        // Creature 7 is a giant, 8 its recoloured twin (colour set 4), 9 a mordel.
        private static readonly CreatureBitmaps Bitmaps = new("BNAMES.DAT") {
            Creatures = new List<CreatureSprite> {
                new() { CreatureId = 7, Name = "gnt", SpriteKeys = new List<string> { "GNT1", "GNT2" } },
                new() { CreatureId = 8, Name = "gnt", SpriteKeys = new List<string> { "GNT1_CS4", "GNT2_CS4" } },
                new() { CreatureId = 9, Name = "mor", SpriteKeys = new List<string> { "MOR1" } },
            },
        };

        [SetUp]
        public void BorrowTheOverrideDirectory() {
            _overrides = new TempOverrideDirectory();
            CreaturePackages.Forget();
            // An idle-only package is legitimate and says which animations play the idle; not what these tests check.
            _packageNotes = ExpectedLog.CaptureAll(new Regex("Creature package '[^']+': "));
            _provider = new OverrideBackedProvider();
            _provider.Fallback.Register("BNAMES.DAT", Bitmaps);
            var z01 = new PaletteResource(CreaturePackages.ReferencePaletteKey);
            for (int i = 0; i < 256; i++) {
                z01.Colors[i] = new GameData.Resources.Palette.Color(GamePalette()[i].R, GamePalette()[i].G, GamePalette()[i].B);
            }
            _provider.Fallback.Register(CreaturePackages.ReferencePaletteKey, z01);
            _owner = new GameObject(nameof(CreaturePackageLoadingTests));
        }

        [TearDown]
        public void ReturnTheOverrideDirectory() {
            _packageNotes?.Dispose();
            Object.DestroyImmediate(_owner);
            _overrides?.Dispose();
            _overrides = null;
            CreaturePackages.Forget();
        }

        [Test]
        public void TheKeyMapsToTheCreaturesFolder() {
            Assert.IsTrue(OverrideResourceLocator.TryMapKey("GNT.CREATURE", typeof(CreaturePackage),
                out string directory, out IReadOnlyList<string> files));
            Assert.AreEqual(Path.Join("Creatures", "GNT"), directory);
            CollectionAssert.AreEqual(new[] { "creature.json" }, files);
        }

        [Test]
        public void NoPackageMeansNull() {
            Assert.IsNull(Find(7));
            Assert.IsNull(Find(42), "a number BNAMES does not know");
        }

        [Test]
        public void ASetPackageCoversEveryTwin() {
            WritePackage("GNT", GamePalette());

            Assert.AreEqual("GNT", Find(7)?.Id);
            Assert.AreEqual("GNT", Find(8)?.Id, "the recoloured twin is drawn from the same set");
            Assert.IsNull(Find(9), "another set is untouched");
        }

        [Test]
        public void ANumberPackageWinsOverTheSet() {
            WritePackage("GNT", GamePalette());
            WritePackage("8", GamePalette());

            Assert.AreEqual("8", Find(8)?.Id);
            Assert.AreEqual("GNT", Find(7)?.Id, "the number folder replaces only its own creature");
        }

        /// <summary>An original-scale sheet is premultiplied too: its invisible texels are black, whatever pen 0's colour.</summary>
        [Test]
        public void AnOriginalScaleSheetsInvisibleTexelsAreBlack() {
            WritePackage("GNT", GamePalette());
            using WorldEntityRenderContext ctx = Context();

            Texture2D sheet = ctx.PackageSheetTextureAsync(Find(7), -1, _owner).GetAwaiter().GetResult();

            Assert.AreEqual(new Color32(0, 0, 0, 0), (Color32)sheet.GetPixel(0, 0), "pen 0 is (0,255,0) in this palette");
        }

        [Test]
        public void AnIndexedSheetIsRecolouredPerTwin() {
            WritePackage("GNT", GamePalette());
            CreaturePackage package = Find(7);
            Assert.IsTrue(package.Indexed);
            using WorldEntityRenderContext ctx = Context();

            Texture2D plain = ctx.PackageSheetTextureAsync(package, -1, _owner).GetAwaiter().GetResult();
            Texture2D twin = ctx.PackageSheetTextureAsync(package, 4, _owner).GetAwaiter().GetResult();

            Assert.AreEqual(0f, plain.GetPixel(0, 0).a, "index 0 is transparent");
            Assert.AreEqual(ZonePalette()[5], plain.GetPixel(1, 0), "drawn through the zone palette");
            Assert.AreEqual(ZonePalette()[9], twin.GetPixel(1, 0), "CS4 remaps pen 5 to pen 9");
            Assert.AreEqual(FilterMode.Point, plain.filterMode, "an original-scale sheet is point-sampled");
        }

        /// <summary>Zones differ in some creature pens; a sheet in Z01's colours is indices in every zone.</summary>
        [Test]
        public void AnIndexedSheetDrawsThroughEachZonesPalette() {
            WritePackage("GNT", GamePalette());
            Color[] otherZone = ZonePalette();
            otherZone[5] = new Color32(200, 10, 10, 255);
            using var fullColour = ExpectedLog.CaptureAll(new Regex("Creature sheet"));
            CreaturePackage package = Find(7);
            using WorldEntityRenderContext z01 = Context();
            using WorldEntityRenderContext other = Context(otherZone);

            Texture2D inZ01 = z01.PackageSheetTextureAsync(package, -1, _owner).GetAwaiter().GetResult();
            Texture2D inOther = other.PackageSheetTextureAsync(package, -1, _owner).GetAwaiter().GetResult();

            Assert.AreEqual(ZonePalette()[5], inZ01.GetPixel(1, 0));
            Assert.AreEqual(otherZone[5], inOther.GetPixel(1, 0), "drawn through the current zone's palette");
            CollectionAssert.IsEmpty(fullColour.Lines, "not drawn in full colour in either zone");
        }

        /// <summary>Twins looked up at the same time share one load of their set's package.</summary>
        [Test]
        public void TwinsLookedUpTogetherLoadThePackageOnce() {
            WritePackage("GNT", GamePalette());
            var gate = new UniTaskCompletionSource();
            _provider.Gate = gate;

            UniTask<CreaturePackage> giant = CreaturePackages.FindAsync(7, _provider, this);
            UniTask<CreaturePackage> twin = CreaturePackages.FindAsync(8, _provider, this);
            gate.TrySetResult();
            CreaturePackage first = giant.GetAwaiter().GetResult();
            CreaturePackage second = twin.GetAwaiter().GetResult();

            Assert.AreSame(first, second);
            Assert.AreEqual(1, _provider.PackageLoads, "one load of GNT.CREATURE");
            Assert.AreEqual(first.Warnings.Count, _packageNotes.Lines.Count, "its warnings logged once");
        }

        [Test]
        public void AFinerSheetIsMipmappedLikeAnHdFrame() {
            WritePackage("GNT", GamePalette(), creatureJson: "{\"Scale\":4}");
            using WorldEntityRenderContext ctx = Context();

            Texture2D sheet = ctx.PackageSheetTextureAsync(Find(7), -1, _owner).GetAwaiter().GetResult();

            Assert.AreEqual(FilterMode.Trilinear, sheet.filterMode);
            Assert.Greater(sheet.mipmapCount, 1);
            Assert.AreEqual(ZonePalette()[5], sheet.GetPixel(1, 0), "still drawn through the zone palette");
        }

        /// <summary>
        /// The defect this guards (D1/D2): a smoothed sheet's mips averaged its transparent texels' colour into its
        /// edges. Premultiplied, the half-covered mip-1 texel divided by its alpha (as the sprite shader does) is the
        /// opaque pen's colour, neither darkened nor tinted by pen 0's.
        /// </summary>
        [Test]
        public void ASmoothedSheetsEdgeIsNotDarkened() {
            WritePackage("GNT", GamePalette(), creatureJson: "{\"Scale\":4}");
            using WorldEntityRenderContext ctx = Context();

            Texture2D sheet = ctx.PackageSheetTextureAsync(Find(7), -1, _owner).GetAwaiter().GetResult();

            Color32 edge = sheet.GetPixels32(1)[0];
            Color32 pen5 = ZonePalette()[5];
            Assert.Greater(edge.a, 0);
            Assert.Less(edge.a, 255, "a half-covered texel: the case where darkening showed");
            Assert.AreEqual(Linear(pen5.r), Linear(edge.r) * 255 / edge.a, 0.02f, "red");
            Assert.AreEqual(Linear(pen5.g), Linear(edge.g) * 255 / edge.a, 0.02f, "green");
            Assert.AreEqual(Linear(pen5.b), Linear(edge.b) * 255 / edge.a, 0.02f, "blue");
        }

        private static float Linear(byte srgb) => Mathf.GammaToLinearSpace(srgb / 255f);

        [Test]
        public void AReorderedPaletteIsDrawnAsRgbaWithAWarning() {
            (byte, byte, byte)[] reordered = GamePalette();
            reordered[5] = (1, 2, 3);
            WritePackage("GNT", reordered);
            ExpectedLog.Expect(LogType.Warning, new Regex("Creature sheet 'GNT'.*full colour"));
            CreaturePackage package = Find(7);
            Assert.IsFalse(CreaturePackages.DrawsAsIndices(package), "decided once, at load");
            using WorldEntityRenderContext ctx = Context();

            Texture2D plain = ctx.PackageSheetTextureAsync(package, -1, _owner).GetAwaiter().GetResult();
            Texture2D twin = ctx.PackageSheetTextureAsync(package, 4, _owner).GetAwaiter().GetResult();

            Color32 pixel = plain.GetPixel(1, 0);
            Assert.AreEqual("1 2 3", $"{pixel.r} {pixel.g} {pixel.b}", "the sheet's own colour");
            Color32 twinPixel = twin.GetPixel(1, 0);
            Assert.AreEqual("1 2 3", $"{twinPixel.r} {twinPixel.g} {twinPixel.b}", "a full-colour sheet is not recoloured");
        }

        /// <summary>A game-palette sheet whose tRNS is not "pen 0 alone transparent" (here pen 0 opaque and pen 5
        /// transparent) is drawn in full colour from its PNG, which honours the tRNS, with one line saying why: drawn
        /// as indices, pen 0 would vanish and pen 5 show, the reverse of what the artist made.</summary>
        [Test]
        public void ATransparencyOtherThanPenZeroIsDrawnInFullColour() {
            WritePackage("GNT", GamePalette(), trns: new byte[] { 255, 255, 255, 255, 255, 0 });
            ExpectedLog.Expect(LogType.Warning, new Regex("Creature sheet 'GNT'.*full colour.*tRNS"));
            CreaturePackage package = Find(7);
            Assert.IsFalse(CreaturePackages.DrawsAsIndices(package), "decided once, at load");
            using WorldEntityRenderContext ctx = Context();

            Texture2D sheet = ctx.PackageSheetTextureAsync(package, -1, _owner).GetAwaiter().GetResult();

            Assert.AreEqual(255, ((Color32)sheet.GetPixel(0, 0)).a, "pen 0 is opaque in this sheet");
            Assert.AreEqual(0, ((Color32)sheet.GetPixel(1, 0)).a, "pen 5 is transparent in this sheet");
        }

        [Test]
        public void ABrokenPackageDrawsTheOriginal() {
            WritePackage("GNT", GamePalette(), creatureJson: "{\"Scale\":0}");
            ExpectedLog.Expect(LogType.Error, new Regex("Creature package folder .*GNT.*not loaded"));

            Assert.IsNull(Find(7));
            Assert.IsNull(Find(8), "the same broken package is not read (or logged) twice");
        }

        [Test]
        public void TwoSheetDocumentsAreRefused() {
            WritePackage("GNT", GamePalette());
            _overrides.Write(Path.Combine("Creatures", "GNT"), "other.json", "{}");
            ExpectedLog.Expect(LogType.Error, new Regex("Creature package folder .*GNT.*not loaded.*2"));

            Assert.IsNull(Find(7));
        }

        private CreaturePackage Find(int creature) =>
            CreaturePackages.FindAsync(creature, _provider, this).GetAwaiter().GetResult();

        private WorldEntityRenderContext Context(Color[] zone = null) {
            var cs4 = new ColorRemapTable("CS4.DAT");
            for (int i = 0; i < ColorRemapTable.Entries; i++) {
                cs4.Lut[i] = (byte)(i == 5 ? 9 : i);
            }
            var provider = new FakeResourceProviderService();
            provider.Register("CS4.DAT", cs4);
            return new WorldEntityRenderContext { Palette = zone ?? ZonePalette(), ResourceProvider = provider };
        }

        // Pen i of the "zone": distinct per pen, exactly representable as bytes.
        private static (byte R, byte G, byte B)[] GamePalette() {
            var palette = new (byte, byte, byte)[256];
            for (int i = 0; i < palette.Length; i++) {
                palette[i] = ((byte)i, (byte)(255 - i), (byte)(i / 2));
            }
            return palette;
        }

        private static Color[] ZonePalette() {
            var colors = new Color[256];
            (byte R, byte G, byte B)[] pens = GamePalette();
            for (int i = 0; i < colors.Length; i++) {
                colors[i] = new Color32(pens[i].R, pens[i].G, pens[i].B, 255);
            }
            return colors;
        }

        private const string Sheet =
            "{\"frames\":[{\"filename\":\"f0\",\"frame\":{\"x\":0,\"y\":0,\"w\":2,\"h\":1},\"rotated\":false,\"trimmed\":false," +
            "\"spriteSourceSize\":{\"x\":0,\"y\":0,\"w\":2,\"h\":1},\"sourceSize\":{\"w\":2,\"h\":1},\"duration\":120}]," +
            "\"meta\":{\"image\":\"sheet.png\",\"size\":{\"w\":2,\"h\":1}," +
            "\"frameTags\":[{\"name\":\"idle_0\",\"from\":0,\"to\":0,\"direction\":\"forward\"}]}}";

        // Creatures/<id>/: creature.json, sheet.json and a 2x1 indexed sheet.png of pens 0 and 5.
        private void WritePackage(string id, (byte R, byte G, byte B)[] palette, string creatureJson = "{\"Scale\":1}", byte[] trns = null) {
            string folder = Path.Combine("Creatures", id);
            _overrides.Write(folder, "creature.json", creatureJson);
            _overrides.Write(folder, "sheet.json", Sheet);
            File.WriteAllBytes(Path.Combine(_overrides.Root, folder, "sheet.png"), IndexedPng(2, 1, new byte[] { 0, 5 }, palette, trns ?? new byte[] { 0 }));
        }

        /// <summary>A valid 8-bit indexed PNG (stored deflate blocks, real CRCs and Adler-32) with tRNS <paramref name="trns"/>.</summary>
        private static byte[] IndexedPng(int w, int h, byte[] indices, (byte R, byte G, byte B)[] palette, byte[] trns) {
            var raw = new List<byte>();
            for (int y = 0; y < h; y++) {
                raw.Add(0);
                for (int x = 0; x < w; x++) {
                    raw.Add(indices[y * w + x]);
                }
            }
            uint a = 1, b = 0;
            foreach (byte v in raw) {
                a = (a + v) % 65521;
                b = (b + a) % 65521;
            }
            var zlib = new List<byte> { 0x78, 0x01, 0x01, (byte)raw.Count, (byte)(raw.Count >> 8), (byte)~raw.Count, (byte)(~raw.Count >> 8) };
            zlib.AddRange(raw);
            zlib.AddRange(BigEndian((b << 16) | a));

            var plte = new List<byte>();
            foreach ((byte r, byte g, byte bl) in palette) {
                plte.Add(r);
                plte.Add(g);
                plte.Add(bl);
            }
            var png = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            var ihdr = new List<byte>();
            ihdr.AddRange(BigEndian((uint)w));
            ihdr.AddRange(BigEndian((uint)h));
            ihdr.AddRange(new byte[] { 8, 3, 0, 0, 0 });
            Chunk(png, "IHDR", ihdr);
            Chunk(png, "PLTE", plte);
            Chunk(png, "tRNS", new List<byte>(trns));
            Chunk(png, "IDAT", zlib);
            Chunk(png, "IEND", new List<byte>());
            return png.ToArray();
        }

        private static void Chunk(List<byte> png, string type, List<byte> data) {
            png.AddRange(BigEndian((uint)data.Count));
            var body = new List<byte>(Encoding.ASCII.GetBytes(type));
            body.AddRange(data);
            png.AddRange(body);
            uint crc = 0xFFFFFFFF;
            foreach (byte v in body) {
                crc ^= v;
                for (int k = 0; k < 8; k++) {
                    crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
                }
            }
            png.AddRange(BigEndian(~crc));
        }

        private static byte[] BigEndian(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };

        /// <summary>The override locator and provider step for what a mod provides, the fake for the rest (BNAMES).</summary>
        private sealed class OverrideBackedProvider : IResourceProviderService {
            public readonly FakeResourceProviderService Fallback = new();

            /// <summary>When set, a package load waits for it, as a real load is not instant.</summary>
            public UniTaskCompletionSource Gate;

            public int PackageLoads { get; private set; }

            public async UniTask<T> LoadAssetAsync<T>(object key, object owner) where T : class {
                if (new OverrideResourceLocator().Locate(key, typeof(T), out IList<IResourceLocation> at)) {
                    if (typeof(T) == typeof(CreaturePackage)) {
                        PackageLoads++;
                        if (Gate != null) {
                            await Gate.Task;
                        }
                    }
                    return (T)OverrideResourceProvider.LoadOverrideObject(at[0].InternalId, typeof(T), key.ToString());
                }
                return await Fallback.LoadAssetAsync<T>(key, owner);
            }

            public void ReleaseAssets(object owner) => Fallback.ReleaseAssets(owner);
        }
    }
}
