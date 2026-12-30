namespace BakAgain.Tests.PlayMode.CutScenes {
    using BakAgain.CutScenes;
    using BakAgain.Tests.TestSupport;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using NUnit.Framework;
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using UnityEngine.Video;

    /// <summary>
    /// A mod's video clips over a cutscene, with a real video: <c>Fixtures~/Clips/steps.webm</c>, 0.5 s of 30 even greys,
    /// 8 to 240 in steps of 8. Left out where the game data is absent: CI's machine need not be able to play video.
    /// </summary>
    [CheckExpectedLog]
    [RequiresShippedGameData]
    [Category("Graphics")]
    public class CutsceneClipsTests {
        private const double Normal = 0.057;
        private static readonly string Steps = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "Clips", "steps.webm");

        private TempOverrideDirectory _dev;
        private GameObject _canvas;
        private RawImage _screen;
        private CutsceneClips _clips;

        [SetUp]
        public void SetUp() {
            _dev = new TempOverrideDirectory();
            _canvas = new GameObject("ClipCanvas", typeof(Canvas));
            _canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _screen = new GameObject("Screen").AddComponent<RawImage>();
            _screen.transform.SetParent(_canvas.transform, false);
            _screen.rectTransform.anchorMin = Vector2.zero;
            _screen.rectTransform.anchorMax = Vector2.one;
            _screen.rectTransform.sizeDelta = Vector2.zero;
            _screen.color = Color.black;
        }

        [TearDown]
        public void TearDown() {
            _clips?.Dispose();
            UnityEngine.Object.DestroyImmediate(_canvas);
            _dev.Dispose();
        }

        private static string Entry(int first, int last, string file = "steps.webm", string more = "") =>
            $"{{\"File\":\"{file}\",\"First\":{first},\"Last\":{last},\"X\":75,\"Y\":66,\"Width\":1445,\"Height\":606{more}}}";

        private CutsceneClips Open(params string[] entries) => OpenIn("Clips/C11", entries);

        private CutsceneClips OpenIn(string folder, params string[] entries) {
            string list = _dev.Write(folder, "clips.json", "{\"Clips\":[" + string.Join(",", entries) + "]}");
            string video = Path.Combine(Path.GetDirectoryName(list), "steps.webm");
            if (!File.Exists(video)) File.Copy(Steps, video);
            return _clips = CutsceneClips.Open("C11.TTM", Enumerable.Range(0, 40).Select(_ => new Frame()).ToList(), _screen);
        }

        private static double Now => Time.realtimeSinceStartupAsDouble;
        private static int Players => UnityEngine.Object.FindObjectsByType<VideoPlayer>(FindObjectsInactive.Include).Length;

        /// <summary>One frame as the frame loop plays it; returns how long the clips say it lasts.</summary>
        private async UniTask<double> Frame(int number) {
            await _clips.BeforeFrameAsync(number - 1, CancellationToken.None);
            double start = Now, seconds = _clips.FrameSeconds(start, Normal);
            while (Now - start < seconds) await UniTask.Yield();
            return seconds;
        }

        private static async UniTask Wait(double seconds) {
            double end = Now + seconds;
            while (Now < end) await UniTask.Yield();
        }

        [UnityTest]
        public IEnumerator TheOverlayCoversItsBox() => UniTask.ToCoroutine(async () => {
            await Open(Entry(1, 4)).ReadyAsync();
            await _clips.BeforeFrameAsync(0, CancellationToken.None);
            RectTransform r = _clips.Overlay.rectTransform;
            Assert.AreEqual(75 / 1600f, r.anchorMin.x, 1e-5f);
            Assert.AreEqual(1 - 672 / 1200f, r.anchorMin.y, 1e-5f);
            Assert.AreEqual(1520 / 1600f, r.anchorMax.x, 1e-5f);
            Assert.AreEqual(1 - 66 / 1200f, r.anchorMax.y, 1e-5f);
            Assert.AreEqual(Vector2.zero, r.sizeDelta);
            Assert.AreSame(_screen.transform, r.parent);
        });

        [UnityTest]
        public IEnumerator ReplacedFramesShareTheClipsLength() => UniTask.ToCoroutine(async () => {
            await Open(Entry(2, 5)).ReadyAsync();
            Assert.AreEqual(Normal, await Frame(1), 1e-9);
            double start = Now;
            for (var f = 2; f <= 5; f++) await Frame(f);
            Assert.AreEqual(0.5, Now - start, 0.05);
            Assert.AreEqual(Normal, await Frame(6), 1e-9);
        });

        [UnityTest]
        public IEnumerator AFolderWithASpaceAndAnAccentPlays() => UniTask.ToCoroutine(async () => {
            string odd = Path.Combine(_dev.Root, "José B #1 100%");
            Directory.CreateDirectory(odd);
            BakAgain.ResourceManagement.BakResourceSettings.OverridePath = odd;
            string own = Path.Combine(odd, "Clips", "C11");
            Directory.CreateDirectory(own);
            File.WriteAllText(Path.Combine(own, "clips.json"), "{\"Clips\":[" + Entry(1, 4) + "]}");
            File.Copy(Steps, Path.Combine(own, "steps.webm"));
            _clips = CutsceneClips.Open("C11.TTM", Enumerable.Range(0, 9).Select(_ => new Frame()).ToList(), _screen);
            await _clips.ReadyAsync();
            await _clips.BeforeFrameAsync(0, CancellationToken.None);
            Assert.IsTrue(_clips.Overlay.enabled);
            BakAgain.ResourceManagement.BakResourceSettings.OverridePath = _dev.Root;
        });

        [UnityTest]
        public IEnumerator AHardCutShowsAtOnce_AFadeInMelts() => UniTask.ToCoroutine(async () => {
            await Open(Entry(1, 4), Entry(10, 13, more: ",\"FadeIn\":0.1")).ReadyAsync();
            Assert.IsFalse(_clips.Overlay.enabled);
            await _clips.BeforeFrameAsync(0, CancellationToken.None);
            Assert.IsTrue(_clips.Overlay.enabled);
            Assert.AreEqual(1f, _clips.Overlay.color.a);

            UniTask next = _clips.BeforeFrameAsync(9, CancellationToken.None);
            var seen = new List<float>();
            while (next.Status == UniTaskStatus.Pending) {
                seen.Add(_clips.Overlay.color.a);
                await UniTask.Yield(PlayerLoopTiming.PostLateUpdate);
            }
            Assert.IsTrue(seen.Any(a => a > 0.05f && a < 0.95f), string.Join(" ", seen));
            await Wait(0.05);
            Assert.AreEqual(1f, _clips.Overlay.color.a);
        });

        [UnityTest]
        public IEnumerator AfterTheClipTheOverlayIsGone() => UniTask.ToCoroutine(async () => {
            await Open(Entry(1, 4)).ReadyAsync();
            for (var f = 1; f <= 4; f++) await Frame(f);
            Assert.IsTrue(_clips.Overlay.enabled);
            await _clips.BeforeFrameAsync(4, CancellationToken.None);
            await Wait(0.2);
            Assert.IsFalse(_clips.Overlay.enabled);
        });

        [UnityTest]
        public IEnumerator TheSameFramesAgain_PlayTheClipAgain() => UniTask.ToCoroutine(async () => {
            await Open(Entry(1, 4)).ReadyAsync();
            for (var f = 1; f <= 5; f++) await Frame(f);
            await Wait(1.5);
            await _clips.BeforeFrameAsync(0, CancellationToken.None);
            Assert.IsTrue(_clips.Overlay.enabled);
            Assert.That(UnityEngine.Object.FindAnyObjectByType<VideoPlayer>().frame, Is.InRange(0, 3));
        });

        [UnityTest]
        public IEnumerator NeverMoreThanTwoPlayers() => UniTask.ToCoroutine(async () => {
            await Open(Enumerable.Range(0, 5).Select(i => Entry(i * 6 + 1, i * 6 + 4)).ToArray()).ReadyAsync();
            int most = 0, shown = 0;
            using var stop = new CancellationTokenSource();
            UniTask.Void(async () => {
                while (!stop.IsCancellationRequested) {
                    most = Math.Max(most, Players);
                    await UniTask.Yield(PlayerLoopTiming.PostLateUpdate);
                }
            });
            for (var i = 0; i < 5; i++) {
                for (var f = 1; f <= 4; f++) await Frame(i * 6 + f);
                if (_clips.Overlay.enabled) shown++;
                await Frame(i * 6 + 5);
                await Wait(1);
            }
            stop.Cancel();
            Assert.AreEqual(2, most);
            Assert.AreEqual(5, shown);
        });

        [UnityTest]
        public IEnumerator AMissingFile_AndABrokenFile_KeepTheNormalSpeed() => UniTask.ToCoroutine(async () => {
            _dev.Write("Clips/C11", "broken.webm", "this is not a video");
            ExpectedLog.Expect(LogType.Warning, "missing\\.webm");
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("VideoPlayer cannot play url"));   // Unity's own line; it cannot be turned off
            ExpectedLog.Expect(LogType.Warning, "broken\\.webm");
            double start = Now;
            await Open(Entry(1, 4, "missing.webm"), Entry(6, 9, "broken.webm")).ReadyAsync();
            Assert.Less(Now - start, 2.2);
            for (var f = 1; f <= 10; f++) Assert.AreEqual(Normal, await Frame(f), 1e-9);
            Assert.IsFalse(_clips.Overlay.enabled);
        });

        // C42 jumps over 50 of its frames. Both clips there would keep the two places, and nothing later would play.
        [UnityTest]
        public IEnumerator ClipsTheScriptJumpsOver_DoNotBlockLaterOnes() => UniTask.ToCoroutine(async () => {
            await Open(Entry(2, 5), Entry(7, 10), Entry(20, 23), Entry(25, 28)).ReadyAsync();
            await Frame(1);
            await Frame(15);
            await Wait(1);
            await _clips.BeforeFrameAsync(19, CancellationToken.None);
            Assert.IsTrue(_clips.Overlay.enabled);
            Assert.AreEqual(2, Players);
        });

        [UnityTest]
        public IEnumerator AClipThatWasLate_DoesNotBlockLaterOnes() => UniTask.ToCoroutine(async () => {
            Open(Entry(1, 1), Entry(2, 2), Entry(20, 23));
            ExpectedLog.Expect(LogType.Warning, "not loaded in time");
            ExpectedLog.Expect(LogType.Warning, "not loaded in time");
            await _clips.BeforeFrameAsync(0, CancellationToken.None);
            await _clips.BeforeFrameAsync(1, CancellationToken.None);
            await _clips.BeforeFrameAsync(2, CancellationToken.None);
            await Wait(1.5);
            await _clips.BeforeFrameAsync(19, CancellationToken.None);
            Assert.IsTrue(_clips.Overlay.enabled);
        });

        [UnityTest]
        public IEnumerator TheFilesCaseDoesNotMatter() => UniTask.ToCoroutine(async () => {
            await Open(Entry(1, 4, "Steps.WEBM")).ReadyAsync();
            await _clips.BeforeFrameAsync(0, CancellationToken.None);
            Assert.IsTrue(_clips.Overlay.enabled);
        });

        // As recorders that write to a pipe leave it. Its frames would race by.
        [UnityTest]
        public IEnumerator AVideoThatDoesNotSayItsLength_KeepsTheNormalSpeed() => UniTask.ToCoroutine(async () => {
            byte[] video = File.ReadAllBytes(Steps);
            int at = Enumerable.Range(0, 1000).First(i => video[i] == 0x44 && video[i + 1] == 0x89 && video[i + 2] == 0x88);
            (video[at], video[at + 1]) = (0xEC, 0x89);   // the Duration element becomes padding
            string folder = Path.Combine(_dev.Root, "Clips", "C11");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "nolength.webm"), video);
            ExpectedLog.Expect(LogType.Warning, "nolength\\.webm");
            await Open(Entry(1, 4, "nolength.webm")).ReadyAsync();
            for (var f = 1; f <= 5; f++) Assert.AreEqual(Normal, await Frame(f), 1e-9);
            Assert.IsFalse(_clips.Overlay.enabled);
        });

        [Test]
        public void AnyFailureToOpen_LeavesTheSceneWithoutClips() {
            ExpectedLog.Expect(LogType.Warning, "clips\\.json");
            _dev.Write("Clips/C11", "clips.json", "{\"Clips\":[" + Entry(1, 4) + "]}");
            Assert.IsNull(CutsceneClips.Open("C11.TTM", Enumerable.Range(0, 9).Select(_ => new Frame()).ToList(), screen: null));
            Assert.IsTrue(UnityEngine.Object.FindObjectsByType<CutsceneClips>().All(c => !c.isActiveAndEnabled));
        }

        [Test]
        public void BrokenJson_NoClips() {
            _dev.Write("Clips/C11", "clips.json", "{");
            ExpectedLog.Expect(LogType.Warning, "clips\\.json");
            Assert.IsNull(CutsceneClips.Open("C11.TTM", new List<Frame>(), _screen));
        }

        [Test]
        public void WithoutAFolder_NoClips() => Assert.IsNull(CutsceneClips.Open("C11.TTM", new List<Frame>(), _screen));

        [UnityTest]
        public IEnumerator DisposeInMidClip_LeavesNothing() => UniTask.ToCoroutine(async () => {
            await Open(Entry(1, 4), Entry(6, 9)).ReadyAsync();
            await Frame(1);
            _clips.Dispose();
            _clips.Dispose();
            await UniTask.NextFrame();
            Assert.AreEqual(0, Players);
            Assert.AreEqual(0, _screen.transform.childCount);
            Assert.IsTrue(UnityEngine.Object.FindAnyObjectByType<CutsceneClips>() == null);
        });

        [UnityTest]
        public IEnumerator ACancelWhileTheClipEnds_Throws() => UniTask.ToCoroutine(async () => {
            await Open(Entry(1, 4)).ReadyAsync();
            await _clips.BeforeFrameAsync(0, CancellationToken.None);
            using var cancel = new CancellationTokenSource();
            UniTask leaving = _clips.BeforeFrameAsync(4, cancel.Token);
            cancel.Cancel();
            bool cancelled = await leaving.SuppressCancellationThrow();
            Assert.IsTrue(cancelled);
        });

        /// <summary>The level (of 255) the overlay's material makes of its texture, on a screen's own colour curve.</summary>
        private static int Shown(RawImage overlay) {
            var quad = new Mesh {
                vertices = new Vector3[] { new(-1, -1), new(-1, 1), new(1, 1), new(1, -1) },
                uv = new Vector2[] { new(0, 0), new(0, 1), new(1, 1), new(1, 0) },
                colors = Enumerable.Repeat(Color.white, 4).ToArray(),
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            var target = new RenderTexture(4, 4, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var draw = new CommandBuffer();
            draw.SetRenderTarget(target);
            draw.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
            var properties = new MaterialPropertyBlock();
            properties.SetTexture("_MainTex", overlay.texture);
            draw.DrawMesh(quad, Matrix4x4.identity, overlay.material, 0, 0, properties);
            UnityEngine.Graphics.ExecuteCommandBuffer(draw);
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = target;
            var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            pixel.ReadPixels(new Rect(2, 2, 1, 1), 0, 0);
            RenderTexture.active = before;
            int level = ((Color32)pixel.GetPixel(0, 0)).g;
            foreach (UnityEngine.Object o in new UnityEngine.Object[] { quad, target, pixel }) UnityEngine.Object.DestroyImmediate(o);
            draw.Dispose();
            return level;
        }

        [UnityTest]
        public IEnumerator TheColoursAreTheFilesOwn() => UniTask.ToCoroutine(async () => {
            await Open(Entry(1, 4)).ReadyAsync();
            await _clips.BeforeFrameAsync(0, CancellationToken.None);
            var player = UnityEngine.Object.FindAnyObjectByType<VideoPlayer>();
            foreach (int picture in new[] { 1, 5, 12, 28 }) {
                while (player.frame < picture) await UniTask.Yield();
                player.Pause();
                await UniTask.DelayFrame(2);
                Assert.AreEqual(player.frame * 8 + 8, Shown(_clips.Overlay), 1, "picture " + player.frame);
                player.Play();
            }
        });
    }
}
