namespace BakAgain.Tests.PlayMode.CutScenes {
    using BakAgain.CutScenes;
    using BakAgain.Graphics;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using GameData.Resources.Animation.FrameCommands;
    using Microsoft.Extensions.Logging.Abstractions;
    using NUnit.Framework;
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    /// <summary>Where the frame loop asks a mod's clips, and that it takes their answer. No video here.</summary>
    [BakAgain.Tests.TestSupport.CheckExpectedLog]
    public class CutsceneClipHookTests {
        private readonly List<string> _trace = new();
        private GameObject _host;
        private CutsceneState _state;

        private sealed class Clips : ICutsceneClips {
            public List<string> Trace;
            public double? Seconds;
            public bool WaitForCancel;
            public int Disposed;

            public UniTask BeforeFrameAsync(int index, CancellationToken token) {
                Trace?.Add("before " + index);
                return WaitForCancel ? UniTask.Never(token) : UniTask.CompletedTask;
            }

            public double FrameSeconds(double frameStart, double normal) => Seconds ?? normal;

            public void Dispose() => Disposed++;
        }

        private sealed class Processor : ICutsceneFrameProcessor {
            public List<string> Trace;
            public int JumpOnFrame = -1;

            public UniTask ProcessFrameRuntimeAsync(IEnumerable<FrameCommand> commands, CutsceneState state,
                CancellationToken cancellationToken, Func<UniTask> showDialogs = null) {
                foreach (FrameCommand c in commands) {
                    int id = ((SetFramesDuration)c).Amount;
                    Trace.Add("draw " + id);
                    if (id == JumpOnFrame) state.GotoTag = 7;
                }
                return UniTask.CompletedTask;
            }

            public UniTask ProcessFrameEditorAsync(IEnumerable<FrameCommand> commands, CutsceneState state, CancellationToken cancellationToken) => UniTask.CompletedTask;
            public UniTask PreloadFrameResourcesAsync(IEnumerable<FrameCommand> commands, CutsceneState state) => UniTask.CompletedTask;
            public void PreloadFrameResourcesEditor(IEnumerable<FrameCommand> commands, CutsceneState state) { }
            public UniTask HoldPaletteCyclesAsync(CutsceneState state, CancellationToken cancellationToken) => UniTask.CompletedTask;
        }

        private static Frame Frame(int id, int? tag = null) =>
            new() { Tag = tag, Commands = new List<FrameCommand> { new SetFramesDuration { Amount = id } } };

        [SetUp]
        public void SetUp() {
            _trace.Clear();
            _host = new GameObject("ClipHookHost");
            RawImage raw = _host.AddComponent<RawImage>();
            raw.texture = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            _state = new CutsceneState(new UiImage(raw), new Color[256]);
        }

        [TearDown]
        public void TearDown() {
            _state.Dispose();
            UnityEngine.Object.DestroyImmediate(_host);
        }

        private CutscenePlayer Player(Processor processor) =>
            new(_state, new BakAgain.UI.InputCore.InputLayerStack(), midiPlayer: null, processor, dialogManager: null);

        [Test]
        public void TheClipsAreAskedOnceBeforeEachFrame_AlsoAfterAJump() {
            _state.Clips = new Clips { Trace = _trace };
            CutscenePlayer player = Player(new Processor { Trace = _trace, JumpOnFrame = 1 });

            Assert.IsTrue(player.PlayCutScene(new List<Frame> { Frame(1), Frame(2), Frame(3, tag: 7) }).GetAwaiter().GetResult());

            Assert.AreEqual(new[] { "before 0", "draw 1", "before 2", "draw 3" }, _trace);
        }

        [Test]
        public void WithoutClipsTheFramesJustPlay() {
            CutscenePlayer player = Player(new Processor { Trace = _trace });
            Assert.IsTrue(player.PlayCutScene(new List<Frame> { Frame(1), Frame(2) }).GetAwaiter().GetResult());
            Assert.AreEqual(new[] { "draw 1", "draw 2" }, _trace);
        }

        [UnityTest]
        public IEnumerator ACancelWhileAClipIsWaitedFor_EndsTheScene() => UniTask.ToCoroutine(async () => {
            _state.Clips = new Clips { WaitForCancel = true };
            CutscenePlayer player = Player(new Processor { Trace = _trace });
            UniTask<bool> scene = player.PlayCutScene(new List<Frame> { Frame(1) });
            await UniTask.Yield();
            player.Cancel();
            Assert.IsFalse(await scene);
            Assert.IsEmpty(_trace);
        });

        [UnityTest]
        public IEnumerator TheFrameLastsAsLongAsTheClipSays() => UniTask.ToCoroutine(async () => {
            _state.Clips = new Clips { Seconds = 0.1 };
            var processor = new CutsceneFrameProcessor(NullLogger<CutsceneFrameProcessor>.Instance, null);
            double start = Time.realtimeSinceStartupAsDouble;
            // 60 ticks is most of a second
            await processor.ProcessFrameRuntimeAsync(new List<FrameCommand> { new SetFramesDuration { Amount = 60 } }, _state, CancellationToken.None);
            Assert.That(Time.realtimeSinceStartupAsDouble - start, Is.InRange(0.09, 0.3));
        });

        [Test]
        public void TheClipsGoWithTheScene_Once() {
            var clips = new Clips();
            _state.Clips = clips;
            _state.Dispose();
            _state.Dispose();
            Assert.AreEqual(1, clips.Disposed);
            Assert.IsNull(_state.Clips);
        }
    }
}
