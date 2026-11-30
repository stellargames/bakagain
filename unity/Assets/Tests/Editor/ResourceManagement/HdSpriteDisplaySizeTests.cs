namespace BakAgain.Tests.Editor.ResourceManagement {
    using System.IO;
    using BakAgain.ResourceManagement;
    using BakAgain.ResourceManagement.Converters;
    using BakAgain.UI;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// A mod's sharper UI image draws at the original's size. Its sidecar (<c>&lt;i&gt;.json</c>) gives the
    /// size as ScaleX/ScaleY, the fractions of the 1600x1200 stage the extractor writes; the UI sizes
    /// elements from the sprite, so a 2x image drew twice as big (enhanced-icons mod).
    /// </summary>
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

        [Test]
        public void AnHdOverrideIsSmoothlyFiltered_AndPixelArtStaysSharp() {
            _texture = OverrideResourceProvider.NewOverrideTexture("BICONS1.BMX#4", drawnSmaller: true);
            Assert.AreEqual(FilterMode.Trilinear, _texture.filterMode);
            Assert.Greater(_texture.mipmapCount, 1, "mipmapped, or a 2x image drawn small aliases");
            Object.DestroyImmediate(_texture);

            _texture = OverrideResourceProvider.NewOverrideTexture("BICONS1.BMX#4", drawnSmaller: false);
            Assert.AreEqual(FilterMode.Point, _texture.filterMode, "a same-size override stays pixel-sharp");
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
