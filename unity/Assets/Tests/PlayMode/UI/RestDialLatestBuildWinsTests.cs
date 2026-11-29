namespace BakAgain.Tests.PlayMode.UI {
    using System.Collections;
    using System.Collections.Generic;
    using BakAgain.CutScenes;
    using BakAgain.UI.Rest;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Config;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;

    /// <summary>
    /// Every hover over the camp dial starts a new stone build, and each one awaits its sprites
    /// before swapping its ring in. A slow older build finishing last put the old gold stone back
    /// (TASK-1155 #5): the newest build for a stage must be the one that stays.
    /// </summary>
    public class RestDialLatestBuildWinsTests {
        private sealed class GatedCache : IResourceCache {
            public UniTaskCompletionSource Gate;
            public Sprite Sprite;

            public async UniTask<T> GetOrLoadAsync<T>(string key) where T : class {
                UniTaskCompletionSource gate = Gate;
                Sprite sprite = Sprite;
                if (gate != null) {
                    await gate.Task;
                }

                return sprite as T;
            }

            public void Clear() { }
        }

        private GameObject _host;
        private Texture2D _ink;

        [TearDown]
        public void TearDown() {
            Object.DestroyImmediate(_host);
            Object.DestroyImmediate(_ink);
        }

        [UnityTest]
        public IEnumerator AnOlderBuildFinishingLast_DoesNotReplaceTheNewerRing() => UniTask.ToCoroutine(async () => {
            _host = new GameObject("RestDial");
            UIDocument doc = _host.AddComponent<UIDocument>();
            doc.panelSettings = BakAgain.Tests.TestSupport.TestPanelSettings.Create();
            await UniTask.Yield();
            VisualElement stage = doc.rootVisualElement;

            _ink = new Texture2D(8, 8);
            Sprite older = Sprite.Create(_ink, new Rect(0, 0, 8, 8), Vector2.zero);
            Sprite newer = Sprite.Create(_ink, new Rect(0, 0, 4, 4), Vector2.zero);
            var encamp = new EncampData("ENCAMP.DAT") {
                ClockEntries = new List<EncampPoint> { new() { X = 10, Y = 10 }, new() { X = 20, Y = 20 } },
            };
            var gate = new UniTaskCompletionSource();
            var cache = new GatedCache { Gate = gate, Sprite = older };

            UniTask first = RestDialView.BuildAsync(stage, cache, encamp, markedHour: 0, highlightedStone: 0);
            cache.Gate = null;
            cache.Sprite = newer;
            await RestDialView.BuildAsync(stage, cache, encamp, markedHour: 0, highlightedStone: 1);
            gate.TrySetResult();
            await first;

            VisualElement ring = stage.Q(RestDialView.LayerName);
            Assert.IsNotNull(ring);
            Assert.AreEqual(newer, ring[0].style.backgroundImage.value.sprite,
                "the older build landed last and replaced the newer ring");
            Assert.AreEqual(1, stage.Query(RestDialView.LayerName).ToList().Count);
        });
    }
}
