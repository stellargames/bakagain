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

        // A tavern's HD fireplace in front of the wall with the torch, mirrored in one of them.
        [Test]
        public void AModPictureDrawnOverTheLoopStaysOnTop([Values] bool mirrored, [Values] bool originalOnTop) {
            Texture2D over = Texture(12, Size, (x, y) => x == 0 ? new Color32(0, 0, 0, 0) : new Color32((byte)(x * 20), 9, (byte)(y * 4), 255));
            try {
                _state.Resources.Add($"{SlotFile}#8", new IndexedTexture(over, new Vector2(12f / Size, 1f)));
                RegisterIndexed(1, 10, Size);
                Draw();
                if (mirrored) {
                    new DrawImageFlippedHorizontally { ImageSlot = Slot, ImageNumber = 8, X = 0, Y = 0 }.ToAction()(_state);
                } else {
                    Draw(8);
                }
                if (originalOnTop) {
                    Draw(1);
                }
                Color32[] before = Pixels(_state.CurrentDirectBuffer);
                Assert.That(before.Count(c => c.Equals(Red)), Is.InRange(48, 52), "it covers a quarter of the box, all but its see-through edge");

                Assert.IsTrue(_state.AdvanceLoops(0.1));

                Color32[] expected = before.Select(c => c.Equals(Red) ? Green : c.Equals(Yellow) ? Blue : c).ToArray();
                CollectionAssert.AreEqual(expected, Pixels(_state.CurrentDirectBuffer));
            } finally {
                Object.DestroyImmediate(over);
            }
        }

        // Two torches, one picture over the other: the slower one's frame stays when the lower one steps.
        [Test]
        public void AMovingPictureOverAnotherKeepsItsOwnFrame() {
            Texture2D over = Texture(12, Size, (x, y) => Black);
            var white = new Color32(255, 255, 255, 255);
            Texture2D sheet = Texture(24, Box.height, (x, y) => x < 12 ? Black : white);
            try {
                var image = new IndexedTexture(over, new Vector2(12f / Size, 1f));
                image.SetLoops(sheet, new[] { new PictureLoop { X = 0, Y = Box.y, Width = 12, Height = Box.height, Frames = 2, Fps = 5 } });
                _state.Resources.Add($"{SlotFile}#10", image);
                Draw();
                Draw(10);
                Assert.IsTrue(_state.AdvanceLoops(0.25), "the upper one steps");
                Assert.AreEqual(96, Pixels(_state.CurrentDirectBuffer).Count(c => c.Equals(white)));

                Assert.IsTrue(_state.AdvanceLoops(0.35), "only the lower one steps");

                Color32[] after = Pixels(_state.CurrentDirectBuffer);
                Assert.AreEqual(96, after.Count(c => c.Equals(white)), "the upper one's frame is still there");
                Assert.AreEqual(48, after.Count(c => c.Equals(Green)), "the lower one's step beside it");
            } finally {
                Object.DestroyImmediate(over);
                Object.DestroyImmediate(sheet);
            }
        }

        // The Dusty Dwarf shows the Rainbow Parrot's room mirrored.
        [Test]
        public void AMirroredPictureMovesMirrored() {
            Texture2D sheet = Texture(Box.width * 2, Box.height, (x, y) => x < Box.width ? y < 4 ? Red : Yellow : x < Box.width + 4 ? Green : Blue);
            try {
                var image = new IndexedTexture(_picture, Vector2.one);
                image.SetLoops(sheet, new[] { new PictureLoop { X = Box.x, Y = Box.y, Width = Box.width, Height = Box.height, Frames = 2, Fps = 10 } });
                _state.Resources.Add($"{SlotFile}#9", image);
                new DrawImageFlippedHorizontally { ImageSlot = Slot, ImageNumber = 9, X = 0, Y = 0 }.ToAction()(_state);
                Color32[] still = Pixels(_state.CurrentDirectBuffer);

                Assert.IsTrue(_state.AdvanceLoops(0.1));

                Color32[] after = Pixels(_state.CurrentDirectBuffer);
                for (int i = 0; i < after.Length; i++) {
                    var at = new Vector2Int(Size - 1 - i % Size, Size - 1 - i / Size);
                    Assert.AreEqual(Box.Contains(at) ? at.x < Box.x + 4 ? Green : Blue : still[i], after[i], $"pixel {i % Size}, {Size - 1 - i / Size}");
                }
            } finally {
                Object.DestroyImmediate(sheet);
            }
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

        private void SetLoop(PictureLoop loop) {
            loop.X = Box.x;
            loop.Y = Box.y;
            loop.Width = Box.width;
            loop.Height = Box.height;
            var image = new IndexedTexture(_picture, Vector2.one);
            image.SetLoops(_sheet, new[] { loop });
            _state.Resources.Add($"{SlotFile}#4", image);
            Draw(4);
        }

        /// <summary>A bird: its box moves with every frame, and the picture is whole again where it was.</summary>
        [Test]
        public void APartThatTravelsLeavesThePictureBehindIt() {
            SetLoop(new PictureLoop { Frames = 2, Fps = 10, StepX = 24, StepY = -8 });
            Color32[] still = Pixels(_state.CurrentDirectBuffer);

            Assert.IsTrue(_state.AdvanceLoops(0.1));

            Color32[] after = Pixels(_state.CurrentDirectBuffer);
            for (int i = 0; i < after.Length; i++) {
                int x = i % Size - 24, y = Size - 1 - i / Size + 8;
                Color32 expected = Box.Contains(new Vector2Int(x, y)) ? y < Box.y + 4 ? Green : Blue : still[i];
                Assert.AreEqual(expected, after[i], $"pixel {i % Size}, {Size - 1 - i / Size}");
            }

            Assert.IsTrue(_state.AdvanceLoops(0.2));
            CollectionAssert.AreEqual(still, Pixels(_state.CurrentDirectBuffer), "back at the start, and gone from where it was");
        }

        /// <summary>Off the pixel grid too: Northwarden's castle moved half a pixel where the bird had been.</summary>
        [Test]
        public void ThePictureComesBackWhereItWas([Values(0, 10, 13, 20, 35)] int at, [Values(0.5f, 0.61f, 0.84f)] float size) {
            // A sharper picture than the screen, smoothly filtered, like every HD one.
            const int width = 100;
            Texture2D fine = Texture(width, width, (x, y) => new Color32((byte)(x * 37 % 256), (byte)(y * 53 % 256), (byte)((x + y) * 2), 255));
            fine.filterMode = FilterMode.Bilinear;
            Texture2D copy = Texture(40, 20, (x, y) => new Color32((byte)((30 + x % 20) * 37 % 256), (byte)((40 + y) * 53 % 256), (byte)((70 + x % 20 + y) * 2), 255));
            copy.filterMode = FilterMode.Bilinear;
            try {
                var image = new IndexedTexture(fine, new Vector2(size, size));
                image.SetLoops(copy, new[] { new PictureLoop { X = 30, Y = 40, Width = 20, Height = 20, Frames = 2, Fps = 10, Pause = 1 } });
                _state.Resources.Add($"{SlotFile}#5", image);
                Draw(5, at, at);
                Color32[] still = Pixels(_state.CurrentDirectBuffer);
                int steps = 0;
                for (int tick = 0; tick < 60; tick++) {
                    if (!_state.AdvanceLoops(tick * 0.05)) {
                        continue;
                    }
                    steps++;
                    Color32[] now = Pixels(_state.CurrentDirectBuffer);
                    int off = 0;
                    for (int i = 0; i < now.Length; i++) {
                        off = Mathf.Max(off, Mathf.Abs(now[i].r - still[i].r), Mathf.Abs(now[i].g - still[i].g));
                    }
                    if (steps % 3 == 0) {   // at rest again; the frames themselves differ along their own edge
                        Assert.LessOrEqual(off, 6, $"step {steps}");
                    }
                }
                Assert.GreaterOrEqual(steps, 3);
            } finally {
                Object.DestroyImmediate(fine);
                Object.DestroyImmediate(copy);
            }
        }

        /// <summary>Between two rounds the picture is still, and the rests are not all as long.</summary>
        [Test]
        public void APartWithAPauseRestsForAWhile() {
            SetLoop(new PictureLoop { Frames = 2, Fps = 10, StepX = 24, Pause = 3 });
            Color32[] still = Pixels(_state.CurrentDirectBuffer);
            var rests = new System.Collections.Generic.List<int>();
            int rest = 0, moving = 0;
            for (int tick = 0; tick < 3200; tick++) {   // 160 s: 50 rounds
                _state.AdvanceLoops(1000 + tick * 0.05);
                bool seen = Pixels(_state.CurrentDirectBuffer).Any(c => c.Equals(Green));
                if (seen) {
                    moving++;
                    if (rest > 4) {
                        rests.Add(rest);
                    }
                    rest = 0;
                } else {
                    rest++;
                }
                if (rest == 6) {
                    CollectionAssert.AreEqual(still, Pixels(_state.CurrentDirectBuffer), "nothing is left of it");
                }
            }
            Assert.That(moving, Is.InRange(80, 110), "the second frame of 50 rounds, two ticks each");
            Assert.That(rests.Average() * 0.05, Is.InRange(2.5, 4.0));
            Assert.Greater(rests.Max() - rests.Min(), 30, "over a second and a half apart");
        }

        /// <summary>Sarth's bird: it goes its own way, and sits on its rock until the next round.</summary>
        [Test]
        public void APartWithAPathFollowsItAndRestsOnItsFirstFrame() {
            // Away from the box, so that every frame differs from the picture.
            var path = new[] { 40, 0, 0, 40, 30, 50 };
            Texture2D sheet = Texture(Box.width * 3, Box.height, (x, y) => x < Box.width ? Green : x < Box.width * 2 ? Blue : Yellow);
            try {
                var image = new IndexedTexture(_picture, Vector2.one);
                image.SetLoops(sheet, new[] { new PictureLoop { Width = Box.width, Height = Box.height, Frames = 3, Fps = 10, Pause = 1, Path = path } });
                _state.Resources.Add($"{SlotFile}#6", image);
                Draw(6);
                Color32[] still = Pixels(_state.CurrentDirectBuffer);
                var seen = new int[3];
                for (int tick = 0; tick < 200; tick++) {
                    _state.AdvanceLoops(tick * 0.05);
                    Color32[] now = Pixels(_state.CurrentDirectBuffer);
                    int frame = now.Any(c => c.Equals(Green)) ? 0 : now.Any(c => c.Equals(Blue)) ? 1 : 2;
                    seen[frame]++;
                    var box = new RectInt(path[frame * 2], path[frame * 2 + 1], Box.width, Box.height);
                    Color32 colour = new[] { Green, Blue, Yellow }[frame];
                    for (int i = 0; i < now.Length; i++) {
                        Color32 expected = box.Contains(new Vector2Int(i % Size, Size - 1 - i / Size)) ? colour : still[i];
                        Assert.AreEqual(expected, now[i], $"tick {tick}, frame {frame}, pixel {i % Size}, {Size - 1 - i / Size}");
                    }
                }
                Assert.Greater(seen[0], 120, "it rests on the first frame");
                Assert.Greater(seen[1], 5);
                Assert.Greater(seen[2], 5);
            } finally {
                Object.DestroyImmediate(sheet);
            }
        }

        [Test]
        public void FramesGoOnInTheRowBelow() {
            Texture2D sheet = Texture(Box.width * 2 + 5, Box.height * 2, (x, y) => y < Box.height ? Red : x < Box.width ? Green : Blue);
            try {
                var image = new IndexedTexture(_picture, Vector2.one);
                image.SetLoops(sheet, new[] { new PictureLoop { X = Box.x, Y = Box.y, Width = Box.width, Height = Box.height, Frames = 4, Fps = 10 } });
                _state.Resources.Add($"{SlotFile}#7", image);
                Draw(7);
                _state.AdvanceLoops(0.25);
                Assert.AreEqual(Box.width * Box.height, Pixels(_state.CurrentDirectBuffer).Count(c => c.Equals(Green)), "the third");
                _state.AdvanceLoops(0.35);
                Assert.AreEqual(Box.width * Box.height, Pixels(_state.CurrentDirectBuffer).Count(c => c.Equals(Blue)), "the fourth");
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
