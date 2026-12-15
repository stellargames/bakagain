namespace BakAgain.Tests.PlayMode.UI {
    using System.Collections;
    using System.Reflection;
    using BakAgain.Audio;
    using BakAgain.ResourceManagement;
    using BakAgain.UI;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Audio;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>
    /// The in-game menu hands the world's track back on Cancel (UI_showMainMenu @0x6de78 keeps
    /// audio_song_sub_1505A(1015)'s return). Found by the random-play bot (TASK-1239): a Cancel pressed
    /// while the menu's own track was still fading in restored the track saved on an EARLIER visit.
    /// </summary>
    public class InGameMenuMusicTests {
        private sealed class BareSongs : IResourceProviderService {
            public UniTask<T> LoadAssetAsync<T>(object key, object owner) where T : class =>
                UniTask.FromResult(new AudioResource(key.ToString()) as T);

            public void ReleaseAssets(object owner) { }
        }

        private const int WorldTrack = 1004;

        [UnityTest]
        public IEnumerator ACancelBeforeTheMenusTrackHasStartedRestoresTheWorldsTrack() =>
            UniTask.ToCoroutine(async () => {
                using var notes = TestSupport.ExpectedLog.CaptureAll(
                    new System.Text.RegularExpressions.Regex("does not contain variant"));
                var midiGo = new GameObject("Music");
                var menuGo = new GameObject("Menu");
                menuGo.SetActive(false);   // no Awake/OnEnable: only the music bracket is under test
                try {
                    MidiPlaybackManager midi = MidiPlaybackManager.Instance;
                    if (midi == null) {
                        midi = midiGo.AddComponent<MidiPlaybackManager>();
                        await UniTask.Yield();
                    }
                    var songs = new BareSongs();
                    midi.StopMusic();
                    await midi.PlayTrackAsync(WorldTrack, songs);
                    Assert.AreEqual(WorldTrack, midi.CurrentTrack, "control: the world's track plays");

                    var menu = menuGo.AddComponent<InGameMenu>();
                    const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Instance;
                    typeof(InGameMenu).GetField("_midi", any).SetValue(menu, midi);
                    typeof(InGameMenu).GetField("_resources", any).SetValue(menu, songs);
                    typeof(InGameMenu).GetMethod("OnAfterShow", any).Invoke(menu, null);
                    typeof(InGameMenu).GetMethod("RestoreWorldTrack", any).Invoke(menu, null);   // Cancel, at once

                    float deadline = Time.realtimeSinceStartup + (float)MusicPlayback.FadeSeconds * 2 + 2f;
                    while (Time.realtimeSinceStartup < deadline) {
                        await UniTask.Yield();
                    }
                    Assert.AreEqual(WorldTrack, midi.CurrentTrack, "a quick Cancel lost the world's track");
                    midi.StopMusic();
                } finally {
                    Object.DestroyImmediate(menuGo);
                    Object.DestroyImmediate(midiGo);
                }
            });
    }
}
