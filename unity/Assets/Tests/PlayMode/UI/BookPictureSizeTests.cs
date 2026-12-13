namespace BakAgain.Tests.PlayMode.UI {
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using BakAgain.Book;
    using GameData.Resources.Book;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.UI;

    /// <summary>The pictures on a book page keep their size when a mod gives the page more pixels (TASK-1283).</summary>
    public class BookPictureSizeTests {
        private readonly List<Object> _made = new();

        [TearDown]
        public void TearDown() {
            foreach (Object o in _made) {
                Object.DestroyImmediate(o);
            }
            _made.Clear();
        }

        private Sprite SpriteOf(int width, int height, float drawnWidth) {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var sprite = Sprite.Create(texture, new Rect(0, 0, width, height), Vector2.one / 2f,
                SpriteDisplay.PixelsPerUnit * width / drawnWidth);
            _made.Add(sprite);
            _made.Add(texture);
            return sprite;
        }

        private static void Set(BookView view, string field, object value) =>
            typeof(BookView).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(view, value);

        // The drawn width of a 144-wide picture as a share of the page.
        private float PictureShare(Sprite background) {
            var host = new GameObject("BookPictureHost");
            _made.Insert(0, host);
            var canvas = host.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var page = new GameObject("Page").AddComponent<RawImage>();
            page.transform.SetParent(host.transform, false);
            var content = new GameObject("Content", typeof(RectTransform));
            content.transform.SetParent(host.transform, false);
            var view = host.AddComponent<BookView>();
            Set(view, "bookCanvas", canvas);
            Set(view, "backgroundImage", page);
            Set(view, "contentRoot", (RectTransform)content.transform);

            view.SetBackground(background);
            var layout = new Page { Images = new List<BookImage> { new() { ImageNumber = 0 } } };
            view.ShowPage(layout, new[] { SpriteOf(144, 258, 144f) }, new Color[256], new List<Paragraph>(), 0);
            RectTransform picture = content.GetComponentsInChildren<Image>().Single().rectTransform;
            return picture.sizeDelta.x / page.rectTransform.sizeDelta.x;
        }

        [Test]
        public void AModsSharperPageDoesNotShrinkThem() {
            Assert.AreEqual(144f / 1280f, PictureShare(SpriteOf(1280, 960, 1280f)), 0.0001f, "the game's own page");
            Assert.AreEqual(144f / 1280f, PictureShare(SpriteOf(1840, 1380, 1280f)), 0.0001f, "a mod's sharper page");
        }
    }
}
