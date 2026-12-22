namespace BakAgain.Tests.PlayMode.CutScenes {
    using System.Collections;
    using System.Linq;
    using System.Threading;
    using BakAgain.CutScenes;
    using BakAgain.CutScenes.AnimationCommands;
    using BakAgain.Graphics;
    using BakAgain.ResourceManagement.Models;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using GameData.Resources.Animation.FrameCommands;
    using GameData.Resources.Image;
    using Microsoft.Extensions.Logging.Abstractions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    /// <summary>A mod picture that moves (TASK-1320): its loops play in place, under whatever is drawn over them.</summary>
    [Category("Graphics")]
    public class CutscenePictureLoopTests {
        private const int Size = 64;
        private const int Slot = 1;
        private const string SlotFile = "SYNTHETIC.BMX";
        private static readonly RectInt Box = new(8, 16, 16, 8);   // from the top left
        private static readonly Color32 Black = new(0, 0, 0, 255), Red = new(255, 0, 0, 255), Yellow = new(255, 255, 0, 255),
            Green = new(0, 255, 0, 255), Blue = new(0, 0, 255, 255);

        private GameObject _host;
        private CutsceneState _state;
        private Texture2D _picture, _sheet;

        [SetUp]
        public void SetUp() {
            _host = new GameObject("CutscenePictureLoopHost");
            RawImage raw = _host.AddComponent<RawImage>();
            raw.texture = new Texture2D(Size, Size, TextureFormat.ARGB32, false);
            var palette = new Color[256];
            for (int i = 0; i < 256; i++) {
                palette[i] = new Color(i / 255f, 0f, 1f, 1f);
            }
            _state = new CutsceneState(new UiImage(raw), palette);
            _state.ImageSlots[Slot] = SlotFile;

            // The box holds frame 0: red above yellow. Frame 1 is green above blue.
            _picture = Texture(Size, Size, (x, y) => !Box.Contains(new Vector2Int(x, y)) ? Black : y < Box.y + 4 ? Red : Yellow);
            _sheet = Texture(Box.width * 2, Box.height, (x, y) => x < Box.width ? y < 4 ? Red : Yellow : y < 4 ? Green : Blue);
            var image = new IndexedTexture(_picture, Vector2.one);
            image.SetLoops(_sheet, new[] { new PictureLoop { X = Box.x, Y = Box.y, Width = Box.width, Height = Box.height, Frames = 2, Fps = 10 } });
            _state.Resources.Add($"{SlotFile}#0", image);
        }

        [TearDown]
        public void TearDown() {
            _state?.Dispose();
            Object.DestroyImmediate(_host);
            Object.DestroyImmediate(_picture);
            Object.DestroyImmediate(_sheet);
        }

        private static Texture2D Texture(int w, int h, System.Func<int, int, Color32> fromTop) {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point };
            var p = new Color32[w * h];
            for (int i = 0; i < p.Length; i++) {
                p[i] = fromTop(i % w, h - 1 - i / w);
            }
            t.SetPixels32(p);
            t.Apply();
            return t;
        }

        private static Color32[] Pixels(RenderTexture source) {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = source;
            var probe = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false, true);
            probe.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            probe.Apply();
            RenderTexture.active = previous;
            Color32[] pixels = probe.GetPixels32();
            Object.DestroyImmediate(probe);
            return pixels;
        }

        private void Draw(int number = 0, int x = 0, int y = 0) =>
            new DrawImage { ImageSlot = Slot, ImageNumber = number, X = x, Y = y }.ToAction()(_state);

        private void RegisterIndexed(int number, int width, int height) {
            var data = new byte[width * height];
            System.Array.Fill(data, (byte)200);
            _state.Resources.Add($"{SlotFile}#{number}", new IndexedTexture(new BmImage("indexed") {
                Width = width, Height = height, ScaleX = width / (double)Size, ScaleY = height / (double)Size, BitMapData = data,
            }));
        }

        [Test]
        public void AStepReplacesTheBoxAndNothingElse() {
            Draw();
            Color32[] before = Pixels(_state.CurrentDirectBuffer);
            Assert.AreEqual(64, before.Count(c => c.Equals(Red)), "the still is drawn");

            Assert.IsTrue(_state.AdvanceLoops(0.1), "the second frame is due");

            Color32[] expected = before.Select(c => c.Equals(Red) ? Green : c.Equals(Yellow) ? Blue : c).ToArray();
            CollectionAssert.AreEqual(expected, Pixels(_state.CurrentDirectBuffer));
        }

        [Test]
        public void TheLoopStartsAgainAndDoesNotRedrawBetweenSteps() {
            Draw();
            Color32[] still = Pixels(_state.CurrentDirectBuffer);
            Assert.IsTrue(_state.AdvanceLoops(0.1));
            Assert.IsFalse(_state.AdvanceLoops(0.15), "still the same frame");
            Assert.IsTrue(_state.AdvanceLoops(0.2));
            CollectionAssert.AreEqual(still, Pixels(_state.CurrentDirectBuffer), "back at the first frame");
        }

        // The temple's priest: drawn over the picture by the same script, close to a torch.
        [Test]
        public void AnOriginalPictureDrawnOverTheLoopStaysOnTop() {
            RegisterIndexed(1, 12, Size);
            Draw();
            Draw(1);
            Color32[] before = Pixels(_state.CurrentDirectBuffer);
            Assert.AreEqual(48, before.Count(c => c.Equals(Red)), "it covers a quarter of the box");

            Assert.IsTrue(_state.AdvanceLoops(0.1));

            Color32[] expected = before.Select(c => c.Equals(Red) ? Green : c.Equals(Yellow) ? Blue : c).ToArray();
            CollectionAssert.AreEqual(expected, Pixels(_state.CurrentDirectBuffer));
        }

        [Test]
        public void TheClipAreaCutsTheLoopToo() {
            _state.ClipArea = new Rect(0, 0, Canonical.Width / 4f - 1, Canonical.Height - 1);   // half the box
            Draw();
            Color32[] before = Pixels(_state.CurrentDirectBuffer);
            Assert.Less(before.Count(c => c.Equals(Red)), 64, "the still is cut");
            Assert.IsTrue(_state.AdvanceLoops(0.1));
            Color32[] expected = before.Select(c => c.Equals(Red) ? Green : c.Equals(Yellow) ? Blue : c).ToArray();
            CollectionAssert.AreEqual(expected, Pixels(_state.CurrentDirectBuffer));
        }

        /// <summary>A box seldom ends on a screen pixel: Cavall Keep's showed a line of the next frame along its edge.</summary>
        [Test]
        public void TheEdgeOfABoxTakesNothingFromTheNextFrame([Values(0.5f, 0.63f, 0.77f, 0.9f, 1.2f, 1.5f)] float size) {
            // Every other frame is the wrong colour. 13 wide and 20 frames: the frames' edges are no round fractions of the sheet.
            var bad = new Color32(255, 0, 255, 255);
            const int width = 13, frames = 20;
            Texture2D sheet = Texture(width * frames, Box.height + 2, (x, y) => x / width % 2 == 1 && y >= 1 && y <= Box.height ? Green : bad);
            try {
                var image = new IndexedTexture(_picture, new Vector2(size, size));
                image.SetLoops(sheet, new[] { new PictureLoop { X = Box.x + 1, Y = Box.y + 1, Width = width, Height = Box.height, SheetY = 1, Frames = frames, Fps = 10 } });
                _state.Resources.Add($"{SlotFile}#3", image);
                for (int frame = 1; frame < frames; frame += 2) {
                    for (int at = 0; at < 100; at += 25) {   // whole screen pixels, so a box edge at a half stays there
                        _state.PrepareBuffers();
                        Draw(3, at, at);
                        Assert.IsTrue(_state.AdvanceLoops((frame + 0.5) / 10));
                        Color32[] after = Pixels(_state.CurrentDirectBuffer);
                        Assert.AreEqual(0, after.Count(c => c.Equals(bad)), $"frame {frame}, drawn at {at}");
                        Assert.Greater(after.Count(c => c.Equals(Green)), 10);
                    }
                }
            } finally {
                Object.DestroyImmediate(sheet);
            }
        }

        [Test]
        public void ANewFrameForgetsTheLoopsOfTheLast() {
            Draw();
            _state.PrepareBuffers();
            Assert.IsFalse(_state.HasPictureLoops);
        }

        /// <summary>The held scene plays the loop, with no palette cycle running.</summary>
        [UnityTest]
        public IEnumerator AHeldPictureMoves() => UniTask.ToCoroutine(async () => {
            Draw();
            await HoldUntil(() => Pixels(_state.OutputBuffer).Any(c => c.Equals(Green)));
        });

        /// <summary>A cycle step redraws the screen: a still mod picture must not vanish under the old one.</summary>
        [UnityTest]
        public IEnumerator APaletteCycleKeepsTheModPictureOnTop() => UniTask.ToCoroutine(async () => {
            _state.Resources.Add($"{SlotFile}#2", new IndexedTexture(_picture, Vector2.one));
            RegisterIndexed(1, Size, Size);
            Draw(1);
            Draw(2);
            _state.SetPaletteCycles(new[] { new CutsceneState.PaletteCycle { Start = 200, End = 204, Direction = 1 } });

            Color32[] shown = null;
            await HoldUntil(() => (shown = Pixels(_state.OutputBuffer)).Any(c => c.a > 0));

            CollectionAssert.AreEqual(Pixels(_state.CurrentDirectBuffer), shown);
        });

        private async UniTask HoldUntil(System.Func<bool> done) {
            var processor = new CutsceneFrameProcessor(NullLogger<CutsceneFrameProcessor>.Instance, null);
            using var stop = new CancellationTokenSource();
            RenderTexture.active = _state.OutputBuffer;
            GL.Clear(false, true, Color.clear);
            RenderTexture.active = null;
            UniTask hold = processor.HoldPaletteCyclesAsync(_state, stop.Token);
            double end = Time.realtimeSinceStartupAsDouble + 2;
            while (!done()) {
                Assert.Less(Time.realtimeSinceStartupAsDouble, end, "nothing was shown in two seconds");
                await UniTask.Yield();
            }
            stop.Cancel();
            await hold.SuppressCancellationThrow();
        }
    }
}
