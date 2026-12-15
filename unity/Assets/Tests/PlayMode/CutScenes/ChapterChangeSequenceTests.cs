namespace BakAgain.Tests.PlayMode.CutScenes {
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using BakAgain.Audio;
    using BakAgain.Core.Services;
    using BakAgain.Core.States;
    using BakAgain.CutScenes;
    using BakAgain.Graphics;
    using BakAgain.ResourceManagement;
    using BakAgain.UI.Navigation;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Audio;
    using GameData.Resources.Data;
    using Microsoft.Extensions.Logging.Abstractions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>
    /// TASK-1175, three steps of the chapter-change sequence the port had out of place.
    /// Item 2: the CHAPTER&lt;n&gt; title card plays over track 1015, started before the
    /// card (playChapterAnimationsAndBook @0x20dd4; <c>playChapterAnimationsAndBook</c>@0x20e23 <c>push 1015</c> then
    /// <c>anim_startChannel</c>). The port asked for no track, so the card played over the closing
    /// chapter's music.
    /// </summary>
    public class ChapterChangeSequenceTests {
        private sealed class Loads : IResourceProviderService, IResourceCache {
            public readonly List<string> Keys = new();
            public readonly ChapterCatalog Catalog = new(ChapterCatalog.ResourceId);

            public UniTask<T> LoadAssetAsync<T>(object key, object owner) where T : class {
                Keys.Add(key.ToString());
                if (key.ToString() == ChapterCatalog.ResourceId) {
                    return UniTask.FromResult(Catalog as T);
                }
                return UniTask.FromResult(typeof(T) == typeof(AudioResource)
                    ? new AudioResource(key.ToString()) as T
                    : null);
            }

            public void ReleaseAssets(object owner) { }

            // The presenter's cache: every cutscene "fails to load", which is all this test needs
            // -- the order in which the card and the song were asked for.
            public UniTask<T> GetOrLoadAsync<T>(string key) where T : class {
                Keys.Add(key);
                return UniTask.FromResult<T>(null);
            }

            public void Clear() { }
        }

        private sealed class NoNavigation : IScreenNavigator {
            public IScreen Current => null;
            public UniTask ResetTo(IScreen root) => UniTask.CompletedTask;
            public UniTask Push(IScreen screen) => UniTask.CompletedTask;
            public UniTask PushAndWaitAsync(IScreen screen) => UniTask.CompletedTask;
            public UniTask Pop() => UniTask.CompletedTask;
            public UniTask Replace(IScreen screen) => UniTask.CompletedTask;
            public UniTask Clear() => UniTask.CompletedTask;
        }

        private sealed class NoView : ICutsceneView {
            public UniTask ShowAsync() => UniTask.CompletedTask;
            public UniTask HideAsync() => UniTask.CompletedTask;
            public void Show() { }
            public void Hide() { }
            public UiImage Canvas => null;
        }

        [UnityTest]
        public IEnumerator TheTitleCardStartsTrack1015BeforeItPlays() => UniTask.ToCoroutine(async () => {
            using var notes = TestSupport.ExpectedLog.CaptureAll(
                new System.Text.RegularExpressions.Regex("does not contain variant|No audio resource"));
            var midiGo = new GameObject("Music");
            try {
                MidiPlaybackManager midi = MidiPlaybackManager.Instance;
                if (midi == null) {
                    midi = midiGo.AddComponent<MidiPlaybackManager>();
                    await UniTask.Yield();
                }
                midi.StopMusic();
                await midi.PlayTrackAsync(MusicPlayback.NoTrack, new Loads());

                var loads = new Loads();
                loads.Catalog.Chapters.Add(new Chapter {
                    Number = 2, IntroAnimation = "CHAPTER2",
                    Parts = { new ChapterPart { Animation = "C21" } },
                });
                var presenter = new CutscenePresenter(NullLogger<CutscenePresenter>.Instance, loads,
                    null, null, null);
                var player = new ChapterScenesPlayer(NullLogger<ChapterScenesPlayer>.Instance, presenter,
                    new NoView(), null, null, loads, new NoNavigation(), null, null, midi);

                await player.PlayAsync(2, ChapterScenesMode.StartOnly);

                int song = loads.Keys.IndexOf(MusicSelection.MainMenuTrack.ToString());
                int card = loads.Keys.IndexOf("CHAPTER2.ADS");
                Assert.That(song, Is.GreaterThanOrEqualTo(0),
                    "track 1015 was never asked for; loads: " + string.Join(", ", loads.Keys));
                Assert.That(song, Is.LessThan(card), "1015 must start before the title card");
                midi.StopMusic();
            } finally {
                Object.DestroyImmediate(midiGo);
            }
        });

        /// <summary>
        /// Item 1: world-loop exit value 2 (DIAL_Z30 @109569: ChangeParty, Teleport 38, Var17=2) is
        /// mode 7 (MainGameLoop @0x6c1da): <c>playChapterAnimationsAndBook(chapter, 3, 1)</c> plays
        /// C93.ADS (_main @0x21645), the world reloads, and the entry's queued teleport is made by
        /// the new loop's first pass (MainGameLoop @0x6c1da) -- after the scene. The port cleared the value
        /// and drained the teleport first, so the scene never played.
        /// </summary>
        [UnityTest]
        public IEnumerator ExitValueTwoPlaysPartThreeBeforeTheQueuedMove() => UniTask.ToCoroutine(async () => {
            var loads = new Loads();
            var presenter = new CutscenePresenter(NullLogger<CutscenePresenter>.Instance, loads,
                null, null, null);
            var scenes = new ChapterScenesPlayer(NullLogger<ChapterScenesPlayer>.Instance, presenter,
                new NoView(), null, null, loads, new NoNavigation(), null, null);
            var session = new BakAgain.Core.GameSession();
            session.SetChapter(9);
            var teleport = new GameData.Resources.Location.PendingTeleport();
            var flow = new GameFlow(NullLogger<GameFlow>.Instance, new NoNavigation(), session, null, null,
                scenes, null, null, null, null, null, null, null, null, null, teleport: teleport);
            teleport.Queue(new GameData.Resources.Location.TeleportDestination {
                Location = new GameData.Resources.Location.Location { ZoneNumber = 1 }, Id = 38,
            });
            session.ChapterTransitionPending = 2;

            typeof(GameFlow).GetMethod("PumpWorldLoop", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(flow, null);
            FieldInfo busy = typeof(GameFlow).GetField("_busy", BindingFlags.NonPublic | BindingFlags.Instance);
            float deadline = Time.realtimeSinceStartup + 5f;
            while ((bool)busy.GetValue(flow) && Time.realtimeSinceStartup < deadline) {
                await UniTask.Yield();
            }

            Assert.That(loads.Keys, Does.Contain("C93.ADS"), "chapter 9's part-3 scene never played");
            Assert.That(teleport.HasAnything, Is.True, "the queued move was made before the scene");
            Assert.That(session.ChapterTransitionPending, Is.EqualTo(0), "the request is taken");
        });

        /// <summary>
        /// Item 3: the chapter goal (DDX chapter + 293) is drawn before the map fades in, so both
        /// come up together (StartGameOrLoadSave @0x20835 <c>ExecuteDialog</c> then the original's StartGameOrLoadSave @0x20835
        /// <c>fadeIn</c>; StartGameOrLoadSave@0x20a7d then fadeIn@0x20aa7). The port showed it
        /// after the fade and the hold, two seconds after the map.
        /// </summary>
        [UnityTest]
        public IEnumerator TheGoalTextComesUpWithTheMapNotAfterIt() => UniTask.ToCoroutine(async () => {
            var go = new GameObject("FullMap");
            try {
                BakAgain.UI.FullMap.FullMapView map = go.AddComponent<BakAgain.UI.FullMap.FullMapView>();
                map.Construct(new Loads(), null, null);
                var group = go.GetComponent<CanvasGroup>();
                float? alphaAtCaption = null;
                map.SetCaption(() => alphaAtCaption = group.alpha);

                await map.ShowAsync();

                Assert.That(alphaAtCaption, Is.Not.Null, "the goal text was never shown with the map");
                Assert.That(alphaAtCaption.Value, Is.EqualTo(0f), "the goal text came up after the map");
            } finally {
                Object.DestroyImmediate(go);
            }
        });
    }
}
