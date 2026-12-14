namespace BakAgain.Tests.PlayMode.UI {
    using BakAgain.ResourceManagement;
    using BakAgain.ResourceManagement.Converters;
    using BakAgain.Core;
    using BakAgain.Tests.TestSupport;
    using BakAgain.UI;
    using BakAgain.UI.Rest;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Palette;
    using NUnit.Framework;
    using System;
    using System.Collections;
    using System.IO;
    using UnityEngine;
    using UnityEngine.AddressableAssets;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    /// <summary>Two faults the HD Art mod showed on the maps and the camp screen (owner, 2026-12-14).</summary>
    public class ModArtUiTests {
        // The map arrow was released before the next direction's picture had loaded, so one frame of every turn drew a white square.
        [UnityTest, RequiresShippedGameData]
        public IEnumerator AnArchiveImageKeepsItsPictureUntilTheNextOneIsThere() => UniTask.ToCoroutine(async () => {
            await Addressables.InitializeAsync().ToUniTask();
            using var dev = new TempOverrideDirectory();
            using var locators = new IsolatedResourceLocators();
            string folder = Path.Combine(dev.Root, "BMX", "MAPICONS");
            Directory.CreateDirectory(folder);
            for (var i = 0; i < 3; i++) {
                var png = new Texture2D(4 + i, 4);
                File.WriteAllBytes(Path.Combine(folder, i + ".png"), png.EncodeToPNG());
                Object.DestroyImmediate(png);
            }
            ResourceManagementInitializer.InitializeResourceManagement();
            var image = new ArchiveImage("MAPICONS.BMX#0");
            await UniTask.WaitUntil(() => Width(image) == 4).Timeout(TimeSpan.FromSeconds(10));

            await UniTask.Yield(PlayerLoopTiming.LastUpdate);   // as the map does: after Addressables' own update, so the load ends next frame
            image.address = "MAPICONS.BMX#1";
            image.address = "MAPICONS.BMX#2";   // turning on before that one has loaded
            for (var frame = 0; frame < 600 && Width(image) != 6; frame++) {
                await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);   // what the frame draws: destroyed objects are gone by now
                Assert.AreNotEqual(0, Width(image), "a frame without a picture (drawn as a white square)");
            }
            await UniTask.DelayFrame(3);
            Assert.AreEqual(6, Width(image), "the last direction asked for stands");
        });

        // The spell symbols are letters of SPELL.FNT; a mod gives its own picture per symbol.
        [UnityTest, RequiresShippedGameData]
        public IEnumerator AModsPictureReplacesASpellSymbol() => UniTask.ToCoroutine(async () => {
            await Addressables.InitializeAsync().ToUniTask();
            using var dev = new TempOverrideDirectory();
            using var locators = new IsolatedResourceLocators();
            string folder = Path.Combine(dev.Root, "Resources", "Fonts", "SPELL");
            Directory.CreateDirectory(folder);
            var png = new Texture2D(100, 108);
            File.WriteAllBytes(Path.Combine(folder, "3.png"), png.EncodeToPNG());
            Object.DestroyImmediate(png);
            File.WriteAllText(Path.Combine(folder, "3.json"), "{\"Width\":50,\"Height\":54}");
            ResourceManagementInitializer.InitializeResourceManagement();

            Assert.IsNull(FontGlyphConverter.ModPictureKey("SPELL.FNT", 4), "no file, nothing asked of Addressables");
            string key = FontGlyphConverter.ModPictureKey("SPELL.FNT", 3);
            var handle = Addressables.LoadAssetAsync<Sprite>(key);
            await handle.ToUniTask();
            Sprite sprite = handle.Result;

            Assert.AreEqual(100, sprite.texture.width, "the mod's pixels");
            Assert.AreEqual(50f, sprite.DisplayWidth(), 0.01f, "at the symbol's own size");
            handle.Release();
        });

        /// <summary>The picture's width; 0 without one, or when its texture has been destroyed.</summary>
        private static int Width(ArchiveImage image) {
            Sprite sprite = image.style.backgroundImage.value.sprite;
            return sprite == null || sprite.texture == null ? 0 : sprite.texture.width;
        }


        // The sundial's shadow swaps palette colours; a mod's picture has none of them, so it was not darkened at all.
        [Test]
        public void TheSundialShadowDarkensAModsPicture() {
            var art = new Texture2D(4, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            // The last pixel happens to be a palette colour: it must not stay behind as a bright speck.
            art.SetPixels32(new[] { new Color32(101, 93, 77, 255), new Color32(102, 94, 78, 255), new Color32(20, 93, 77, 128), new Color32(200, 200, 200, 255) });
            art.Apply();
            var sprite = Sprite.Create(art, new Rect(0, 0, 4, 1), Vector2.zero);
            var colors = new GameData.Resources.Palette.Color[256];
            for (var i = 0; i < colors.Length; i++) {
                colors[i] = new GameData.Resources.Palette.Color { R = 200, G = 200, B = 200 };
            }
            Texture2D shaded = RestDialShading.Build(sprite, new PaletteResource("TEST.PAL") { Colors = colors });
            try {
                Color32[] px = shaded.GetPixels32();
                Assert.AreEqual(new Color32(61, 53, 37, 255), px[0]);
                Assert.AreEqual(new Color32(0, 53, 37, 128), px[2], "clamped at black, see-through as before");
                Assert.AreEqual(new Color32(160, 160, 160, 255), px[3]);
                Assert.AreEqual(FilterMode.Bilinear, shaded.filterMode);
            } finally {
                Object.DestroyImmediate(shaded);
                Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(art);
            }
        }

        /// <summary>UI Toolkit draws a triangle only when its corners run clockwise; in the afternoon the
        /// shadow's tip is on the other side of the gnomon.</summary>
        [TestCase(-100f, TestName = "TheShadowIsDrawnInTheMorning")]
        [TestCase(100f, TestName = "TheShadowIsDrawnInTheAfternoon")]
        public void TheShadowIsWoundClockwise(float tipX) {
            Vector2 apex = new(0, 0), pivot = new(0, 200);
            Vector2[] p = RestDialShadow.Clockwise(apex, pivot, new Vector2(tipX, 60));
            Vector2 a = p[1] - p[0], b = p[2] - p[0];
            Assert.Greater(a.x * b.y - a.y * b.x, 0, "clockwise with y down");
        }
    }
}
