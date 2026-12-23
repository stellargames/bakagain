namespace BakAgain.Tests.PlayMode.UI {
    using System.Linq;
    using BakAgain.ResourceManagement.Converters;
    using BakAgain.ResourceManagement.Models;
    using BakAgain.UI;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>The wall behind a speaker moves when a mod's picture does (TASK-1320).</summary>
    [Category("Graphics")]
    public class PictureLoopViewTests {
        // Two rows of two frames, 4x2 each, every frame its own colour above black.
        private static readonly Color32[] Colours = { new(200, 0, 0, 255), new(0, 200, 0, 255), new(0, 0, 200, 255), new(200, 200, 0, 255) };
        private Texture2D _picture, _sheet;
        private IndexedTexture _image;

        [SetUp]
        public void SetUp() {
            _picture = new Texture2D(40, 20, TextureFormat.RGBA32, false, true);
            _sheet = new Texture2D(8, 4, TextureFormat.RGBA32, false, true);
            _sheet.SetPixels32(Enumerable.Range(0, 32).Select(i => {
                int x = i % 8, y = 3 - i / 8;
                return y % 2 == 0 ? Colours[y / 2 * 2 + x / 4] : new Color32(0, 0, 0, 255);
            }).ToArray());
            _sheet.Apply();
            _image = new IndexedTexture(_picture, Vector2.one);
        }

        [TearDown]
        public void TearDown() {
            Object.DestroyImmediate(_picture);
            Object.DestroyImmediate(_sheet);
        }

        // Squeezed into the travel viewport, the picture's empty right columns let a strip of the scene through.
        [Test]
        public void TheWallBehindASpeakerIsAsLargeAsTheScenesOwnPicture() {
            var sprite = Sprite.Create(_picture, new Rect(0, 0, 40, 20), Vector2.zero, SpriteDisplay.PixelsPerUnit / 2f);
            var wall = new VisualElement();
            DialogManager.ShowSpeakerBackdrop(wall, sprite);
            Object.DestroyImmediate(sprite);
            Assert.AreEqual((75f, 66f, 80f, 40f), (wall.style.left.value.value, wall.style.top.value.value,
                wall.style.width.value.value, wall.style.height.value.value));
        }

        private PictureLoopView Add(PictureLoop loop) {
            loop.X = 10; loop.Y = 5; loop.Width = 4; loop.Height = 2; loop.Frames = 4; loop.Fps = 10;
            _image.SetLoops(_sheet, new[] { loop });
            var host = new VisualElement();
            PictureLoopView.AddAll(host, _image);
            return (PictureLoopView)host.Children().Single();
        }

        private static Color32[] Shown(VisualElement view) {
            Texture2D frame = view.style.backgroundImage.value.texture;
            Assert.IsTrue(frame.isDataSRGB, "the UI reads colours, not raw values");
            // The stored bytes, copied and not drawn: CI's software renderer turned a drawn 200 into 180.
            var target = new RenderTexture(frame.width, frame.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            target.Create();
            Graphics.CopyTexture(frame, target);
            RenderTexture.active = target;
            var probe = new Texture2D(frame.width, frame.height, TextureFormat.RGBA32, false, linear: true);
            probe.ReadPixels(new Rect(0, 0, frame.width, frame.height), 0, 0);
            RenderTexture.active = null;
            Color32[] pixels = probe.GetPixels32();
            Object.DestroyImmediate(probe);
            Object.DestroyImmediate(target);
            return pixels;
        }

        [Test]
        public void EveryFrameIsShownInItsPlaceWithItsOwnColours() {
            PictureLoopView view = Add(new PictureLoop());
            Assert.AreEqual(Length.Percent(10), view.style.width.value);
            Assert.AreEqual(Length.Percent(10), view.style.height.value);
            for (int f = 0; f < 4; f++) {
                view.Show(f * 0.1 + 0.05);
                Assert.AreEqual(Length.Percent(25), view.style.left.value);
                Assert.AreEqual(Length.Percent(25), view.style.top.value);
                Color32[] pixels = Shown(view);
                Assert.AreEqual(Colours[f], pixels[4], $"frame {f}, its upper row");
                Assert.AreEqual(new Color32(0, 0, 0, 255), pixels[0], $"frame {f}, its lower row");
            }
        }

        [Test]
        public void APartThatTravelsMovesAndIsHiddenWhileItRests() {
            PictureLoopView view = Add(new PictureLoop { StepX = 2, Pause = 5 });
            var left = new System.Collections.Generic.HashSet<float>();
            bool rested = false;
            for (double t = 0; t < 5.4; t += 0.05) {   // one round and its rest
                view.Show(t);
                if (view.style.visibility.value == Visibility.Hidden) {
                    rested = true;
                } else {
                    left.Add(view.style.left.value.value);
                }
            }
            Assert.IsTrue(rested);
            CollectionAssert.AreEquivalent(new[] { 25f, 30f, 35f, 40f }, left);
        }
    }
}
