namespace BakAgain.Tests.Editor.ResourceManagement {
    using System.Collections.Generic;
    using BakAgain;
    using BakAgain.Core;
    using BakAgain.ResourceManagement.Converters;
    using NUnit.Framework;
    using UnityEngine;

    /// <summary>TASK-1278: Enhanced cuts the original's blocky stone buttons round, and only those.</summary>
    public class StoneRimTests {
        private readonly List<Object> _made = new();
        private bool _enhanced;

        [SetUp]
        public void SetUp() {
            _enhanced = GameOptions.Enhanced;
            GameOptions.Enhanced = true;
        }

        [TearDown]
        public void TearDown() {
            GameOptions.Enhanced = _enhanced;
            foreach (Object o in _made) Object.DestroyImmediate(o);
            _made.Clear();
        }

        // A disc in 5 x 6 blocks like BICONS', or a full square.
        private Sprite Art(int scale, bool disc) {
            int w = 165 * scale, h = 168 * scale;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) {
                float x = (i % w / (5 * scale) + 0.5f) / 33f - 0.5f, y = (i / w / (6 * scale) + 0.5f) / 28f - 0.5f;
                px[i] = !disc || x * x + y * y < 0.25f ? new Color32(90, 80, 50, 255) : default;
            }
            t.SetPixels32(px);
            t.Apply();
            Sprite s = SpriteUnityConverter.CreateSprite(t, 165f);
            _made.Add(t);
            _made.Add(s);
            return s;
        }

        private Sprite Cut(Sprite from) {
            Sprite cut = StoneRim.For(from);
            if (cut != from) {
                _made.Add(cut);
                _made.Add(cut.texture);
            }
            return cut;
        }

        [Test]
        public void AnOriginalStoneIsCutOnceAndDrawsAtItsOwnSize() {
            Sprite from = Art(1, disc: true);
            Sprite cut = Cut(from);
            Assert.AreNotSame(from, cut);
            Assert.AreEqual(new Vector2(165f, 168f), cut.DisplaySize());
            Assert.AreSame(cut, StoneRim.For(Art(1, disc: true)), "the same art loaded again gives the same stone");
        }

        [Test]
        public void EverythingElseIsLeftAlone() {
            Sprite square = Art(1, disc: false), sharp = Art(2, disc: true), stone = Art(1, disc: true);
            Assert.AreSame(square, Cut(square), "not a disc");
            Assert.AreSame(sharp, Cut(sharp), "a mod's sharper stone has its own edge");
            GameOptions.Enhanced = false;
            Assert.AreSame(stone, Cut(stone), "Classic keeps the original's pixels");
        }
    }
}
