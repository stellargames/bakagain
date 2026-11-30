namespace BakAgain.Tests.PlayMode.UI {
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using BakAgain.Core;
    using BakAgain.Core.Services;
    using BakAgain.CutScenes;
    using BakAgain.UI;
    using GameData.Resources.Config;
    using BakAgain.UI.Rest;
    using Cysharp.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;

    /// <summary>
    /// On the camp screen's first open the dial build waits for the shaded artwork, and it used to
    /// read the hovered stone BEFORE that wait. A hover in that moment whose load finished first
    /// then lost to the open's build, which carried the old "no stone hovered" (TASK-1155 #5,
    /// found by the v0.8.3 release review).
    /// </summary>
    public class CampDialFirstOpenRaceTests {
        private sealed class PerCallGatedCache : IResourceCache {
            public readonly List<UniTaskCompletionSource> PaletteGates = new();
            public readonly Dictionary<int, Sprite> Stones = new();
            public Texture2D Ink;

            public async UniTask<T> GetOrLoadAsync<T>(string key) where T : class {
                if (key == "OPTIONS.PAL") {
                    var gate = new UniTaskCompletionSource();
                    PaletteGates.Add(gate);
                    await gate.Task;
                    return null;
                }
                int hash = key.IndexOf('#');
                if (hash > 0 && key.StartsWith(EncampDial.StoneIconSet)) {
                    int icon = int.Parse(key.Substring(hash + 1));
                    if (!Stones.TryGetValue(icon, out Sprite s)) {
                        s = Sprite.Create(Ink, new Rect(0, 0, 1 + icon % 8, 1 + icon % 8), Vector2.zero);
                        Stones[icon] = s;
                    }
                    return s as T;
                }
                return null;
            }

            public void Clear() { }
        }

        private GameObject _host;
        private PerCallGatedCache _cache;

        [TearDown]
        public void TearDown() {
            Object.DestroyImmediate(_host);
            if (_cache != null) {
                foreach (Sprite s in _cache.Stones.Values) {
                    Object.DestroyImmediate(s);
                }
                Object.DestroyImmediate(_cache.Ink);
            }
        }

        [UnityTest]
        public IEnumerator AHoverDuringTheFirstOpen_KeepsItsGoldStone() => UniTask.ToCoroutine(async () => {
            _host = new GameObject("Camp");
            _host.SetActive(false);
            UIDocument doc = _host.AddComponent<UIDocument>();
            doc.panelSettings = BakAgain.Tests.TestSupport.TestPanelSettings.Create();
            CampMenu camp = _host.AddComponent<CampMenu>();
            camp.enabled = false;   // its OnEnable wants the whole screen; the dial build does not
            _host.SetActive(true);
            await UniTask.Yield();
            doc.rootVisualElement.Add(new VisualElement { name = "BakStage" });

            _cache = new PerCallGatedCache { Ink = new Texture2D(8, 8) };
            var session = new GameSession();
            var encamp = new EncampData("ENCAMP.DAT") { ClockEntries = new List<EncampPoint>() };
            for (var i = 0; i < 8; i++) {
                encamp.ClockEntries.Add(new EncampPoint { X = i * 10, Y = 0 });
            }
            const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(CampMenu).GetField("_resources", F).SetValue(camp, _cache);
            typeof(CampMenu).GetField("_clock", F).SetValue(camp, new GameClock(session));
            typeof(CampMenu).GetField("_encamp", F).SetValue(camp, encamp);
            FieldInfo hovered = typeof(CampMenu).GetField("_hoveredStone", F);
            MethodInfo build = typeof(CampMenu).GetMethod("BuildDialStonesAsync", F);

            // The open's build, then a hover on stone 5 while the artwork is still loading.
            hovered.SetValue(camp, -1);
            var open = (UniTask)build.Invoke(camp, null);
            hovered.SetValue(camp, 5);
            var hover = (UniTask)build.Invoke(camp, null);
            Assert.AreEqual(2, _cache.PaletteGates.Count, "control: both builds wait on the artwork");

            // The hover's load comes back first.
            _cache.PaletteGates[1].TrySetResult();
            await hover;
            _cache.PaletteGates[0].TrySetResult();
            await open;

            VisualElement stage = doc.rootVisualElement.Q("BakStage");
            VisualElement ring = stage.Q(RestDialView.LayerName);
            Assert.IsNotNull(ring);
            int now = new GameClock(session).HourOfDay;
            Sprite gold = _cache.Stones[EncampDial.IconFor(5, now, 5, -1, -1, -1)];
            Assert.AreEqual(gold, ring[5].style.backgroundImage.value.sprite,
                "the open's build landed last and took the hovered stone's gold away");
        });
    }
}
