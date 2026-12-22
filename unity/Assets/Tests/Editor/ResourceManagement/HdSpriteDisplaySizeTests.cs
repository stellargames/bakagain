namespace BakAgain.Tests.Editor.ResourceManagement {
    using System.IO;
    using BakAgain.ResourceManagement;
    using BakAgain.ResourceManagement.Converters;
    using BakAgain.UI;
    using NUnit.Framework;
    using UnityEngine;
    using BakAgain.Tests.TestSupport;
    using UnityEngine.UIElements;

    /// <summary>
    /// A mod's sharper UI image draws at the original's size. Its sidecar (<c>&lt;i&gt;.json</c>) gives the
    /// size as ScaleX/ScaleY, the fractions of the 1600x1200 stage the extractor writes; the UI sizes
    /// elements from the sprite, so a 2x image drew twice as big (enhanced-icons mod).
    /// </summary>
    [CheckExpectedLog]
    public class HdSpriteDisplaySizeTests {
        private Texture2D _texture;
        private string _dir;

        [TearDown]
        public void TearDown() {
            Object.DestroyImmediate(_texture);
            if (_dir != null && Directory.Exists(_dir)) {
                Directory.Delete(_dir, true);
            }
        }

        private static byte[] Png(int w, int h) {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            byte[] png = t.EncodeToPNG();
            Object.DestroyImmediate(t);
            return png;
        }

        [Test]
        public void AnUpperCasePngFindsItsSidecarAndNeverReadsItselfAsJson() {
            // TASK-1202: "0.PNG".Replace(".png", ".json") is "0.PNG", so the PNG was parsed as JSON.
            _dir = Path.Combine(Path.GetTempPath(), "bak-t1202-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            string png = Path.Combine(_dir, "0.PNG");
            File.WriteAllBytes(png, Png(4, 4));
            Assert.IsNull(OverrideResourceProvider.ReadMetaData(png), "no sidecar: none read");

            File.WriteAllText(Path.Combine(_dir, "0.JSON"), "{\"Width\":42}");
            Assert.AreEqual(42, OverrideResourceProvider.ReadMetaData(png)?.Width, "an upper-case sidecar is found");
        }

        // TASK-1320: the moving parts of a picture, in <i>.loop.png|jpg beside it.
        [Test]
        public void APicturesLoopsAreReadFromItsSidecarAndSheet() {
            using var image = LoopPicture("{\"Loops\":[{\"X\":2,\"Y\":3,\"Width\":4,\"Height\":5,\"SheetY\":0,\"Frames\":3,\"Fps\":12}]}", Png(12, 5));
            Assert.AreEqual(1, image.Loops.Count);
            Assert.AreEqual(3, image.Loops[0].Frames);
            Assert.IsFalse(image.LoopSheet.isDataSRGB, "raw, like the picture");
            Object.DestroyImmediate(image.LoopSheet);
        }

        [Test]
        public void ALoopThatDoesNotFitLeavesThePictureStill(
            [Values("\"X\":7", "\"Frames\":4", "\"Fps\":0", "\"SheetY\":1", "\"Width\":0", "\"StepX\":3", "\"StepY\":-2", "\"Pause\":-1",
                "\"Path\":[0,0,1,1]", "\"Path\":[0,0,7,0,0,0]", "\"Path\":[0,0,0,-1,0,0]", "\"Path\":[]")] string wrong) {
            ExpectedLog.Expect(LogType.Warning, "loop");
            using var image = LoopPicture("{\"Loops\":[{\"X\":2,\"Y\":3,\"Width\":4,\"Height\":5,\"Frames\":3,\"Fps\":12," + wrong + "}]}", Png(12, 5));
            Assert.IsEmpty(image.Loops);
        }

        [Test]
        public void ALoopMayFollowAPathAndUseSeveralRows() {
            using var image = LoopPicture("{\"Loops\":[{\"Width\":4,\"Height\":5,\"Frames\":3,\"Fps\":12,\"Path\":[6,5,0,0,3,2]}]}", Png(9, 10));
            Assert.AreEqual(1, image.Loops.Count);
            CollectionAssert.AreEqual(new[] { 6, 5, 0, 0, 3, 2 }, image.Loops[0].Path);
            Object.DestroyImmediate(image.LoopSheet);
        }

        [Test]
        public void LoopsWithoutASheetLeaveThePictureStill() {
            ExpectedLog.Expect(LogType.Warning, "loop");
            using var image = LoopPicture("{\"Loops\":[{\"Width\":4,\"Height\":5,\"Frames\":3,\"Fps\":12}]}", null);
            Assert.IsEmpty(image.Loops);
        }

        private BakAgain.ResourceManagement.Models.IndexedTexture LoopPicture(string sidecar, byte[] sheet) {
            _dir = Path.Combine(Path.GetTempPath(), "bak-t1320-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            string png = Path.Combine(_dir, "0.png");
            File.WriteAllText(Path.Combine(_dir, "0.json"), sidecar);
            if (sheet != null) {
                File.WriteAllBytes(Path.Combine(_dir, "0.loop.png"), sheet);
            }
            _texture = new Texture2D(10, 10);
            var image = new BakAgain.ResourceManagement.Models.IndexedTexture(_texture, Vector2.one);
            OverrideResourceProvider.LoadLoops(image, png);
            return image;
        }

        [Test]
        public void AnHdOverrideIsSmoothlyFiltered() {
            _texture = OverrideResourceProvider.DecodeOverride("BICONS1.BMX#4", Png(330, 336), displayWidth: 165f);
            Assert.AreEqual(FilterMode.Trilinear, _texture.filterMode);
            Assert.Greater(_texture.mipmapCount, 1, "mipmapped, or a 2x image drawn small aliases");
        }

        // The cutscene buffers hold raw palette values: read as sRGB, a mod's DIALOG.SCX came out much too dark.
        [Test]
        public void ACutscenePictureIsReadRawAndAMenusIsNot([Values(0f, 165f)] float displayWidth) {
            _texture = OverrideResourceProvider.DecodeOverride("DIALOG.SCX", Png(330, 336), displayWidth, linear: true);
            Assert.IsFalse(_texture.isDataSRGB, "raw for a cutscene");
            Object.DestroyImmediate(_texture);
            _texture = OverrideResourceProvider.DecodeOverride("DIALOG.SCX", Png(330, 336), displayWidth);
            Assert.IsTrue(_texture.isDataSRGB, "sRGB for the UI");
        }

        // TASK-1298: a mod's big pictures as JPG, the transparency in a grey PNG beside it.
        [Test]
        public void AJpgTakesItsTransparencyFromItsMask([Values(0f, 8f)] float displayWidth, [Values] bool linear) {
            byte[] jpg = Encoded(16, _ => Color.red, t => t.EncodeToJPG(95)), mask = Encoded(16, x => x < 8 ? Color.black : Color.white, t => t.EncodeToPNG());
            _texture = OverrideResourceProvider.DecodeOverride("DIALOG.SCX", jpg, displayWidth, linear, mask);

            Assert.AreEqual(0, ((Color32)_texture.GetPixel(2, 8)).a, "black is see-through");
            Assert.AreEqual(255, ((Color32)_texture.GetPixel(13, 8)).a, "white is solid");
            Assert.Greater(_texture.GetPixel(13, 8).r, 0.95f, "the JPG's own colour");
            Assert.AreEqual(displayWidth > 0, _texture.mipmapCount > 1, "still mipmapped when drawn smaller");
            Assert.AreEqual(!linear, _texture.isDataSRGB, "still in its colour space");
        }

        [Test]
        public void AMaskOfAnotherSizeIsRefused() =>
            Assert.IsNull(OverrideResourceProvider.DecodeOverride("DIALOG.SCX", Encoded(16, _ => Color.red, t => t.EncodeToJPG()), 0f, mask: Png(8, 8)));

        [Test]
        public void AModsJpgIsFoundAfterItsPngAndOnlyAJpgHasAMask() {
            OverrideResourceLocator.TryMapKey("ACT002.BMX#0", typeof(Sprite), out _, out var names);
            CollectionAssert.AreEqual(new[] { "0.png", "0.jpg" }, names);
            _dir = Path.Combine(Path.GetTempPath(), "bak-t1298-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            File.WriteAllBytes(Path.Combine(_dir, "0.mask.png"), new byte[] { 1 });
            Assert.IsNotNull(OverrideResourceProvider.ReadMask(Path.Combine(_dir, "0.jpg")));
            Assert.IsNull(OverrideResourceProvider.ReadMask(Path.Combine(_dir, "0.png")));
        }

        private static byte[] Encoded(int size, System.Func<int, Color> column, System.Func<Texture2D, byte[]> encode) {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int i = 0; i < size * size; i++) {
                t.SetPixel(i % size, i / size, column(i % size));
            }
            byte[] bytes = encode(t);
            Object.DestroyImmediate(t);
            return bytes;
        }

        // ScxTileBaker reads OPTIONS0.SCX's palette indices; a mod's PNG was parsed as JSON for it, with a warning.
        [Test]
        public void APngIsNoOverrideForPaletteIndices() {
            Assert.IsFalse(OverrideResourceLocator.TryMapKey("OPTIONS0.SCX", typeof(GameData.Resources.Image.BackgroundImage), out _, out _));
            Assert.IsTrue(OverrideResourceLocator.TryMapKey("OPTIONS0.SCX", typeof(Sprite), out _, out _));
        }

        // Every image the extractor writes has a sidecar, so a modder's same-size edit keeps one: it
        // must stay pixel-sharp (code review of 0.8.5).
        [Test]
        public void ASameSizeOverrideWithItsSidecarStaysSharp() {
            _texture = OverrideResourceProvider.DecodeOverride("BICONS1.BMX#4", Png(165, 168), displayWidth: 165f);
            Assert.AreEqual(FilterMode.Point, _texture.filterMode);
            Assert.AreEqual(1, _texture.mipmapCount);
        }

        [Test]
        public void TheSidecarsCanonicalWidthIsTheDisplayWidth() {
            Assert.AreEqual(144f, DisplayWidthOf("BOOK", "{\"Width\":144,\"ScaleX\":0.1125}"), 0.01f);
        }

        [Test]
        public void ABookImagesScaleXIsAFractionOfTheBookFrame() {
            Assert.AreEqual(144f, DisplayWidthOf("BOOK", "{\"ScaleX\":0.1125}"), 0.01f, "1280 wide, not 1600");
        }

        private float DisplayWidthOf(string set, string json) {
            _dir = Path.Combine(Path.GetTempPath(), "hd-sprite-" + System.Guid.NewGuid().ToString("N"));
            string dir = Path.Combine(_dir, "BMX", set);
            Directory.CreateDirectory(dir);
            string png = Path.Combine(dir, "0.png");
            File.WriteAllText(Path.ChangeExtension(png, ".json"), json);
            return OverrideResourceProvider.SidecarDisplayWidth(png);
        }

        [Test]
        public void ASpriteFromTheGameDrawsAtItsPixelSize() {
            _texture = new Texture2D(165, 168);
            Sprite sprite = SpriteUnityConverter.CreateSprite(_texture);

            Assert.AreEqual(new Vector2(165, 168), sprite.DisplaySize());
        }

        [Test]
        public void AnHdOverrideDrawsAtTheSizeItsSidecarGives() {
            _dir = Path.Combine(Path.GetTempPath(), "hd-sprite-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            string png = Path.Combine(_dir, "4.png");
            File.WriteAllText(Path.ChangeExtension(png, ".json"), "{\"ScaleX\":0.103125,\"ScaleY\":0.14}");
            _texture = new Texture2D(330, 336);

            Sprite sprite = SpriteUnityConverter.CreateSprite(_texture,
                OverrideResourceProvider.SidecarDisplayWidth(png));
            var element = new VisualElement();
            element.SetBackgroundSpriteNativeSizeTopLeft(sprite);

            Assert.AreEqual(165f, sprite.DisplaySize().x, 0.01f);
            Assert.AreEqual(168f, sprite.DisplaySize().y, 0.01f);
            Assert.AreEqual(165f, element.style.backgroundSize.value.x.value, 0.01f,
                "the UI draws it at the original's size, not its pixel size");
        }
    }
}
