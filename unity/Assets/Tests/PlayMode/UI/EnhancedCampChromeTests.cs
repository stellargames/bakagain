namespace BakAgain.Tests.PlayMode.UI {
    using System.Reflection;
    using BakAgain.Core;
    using BakAgain.UI;
    using GameData.Resources.Config;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>TASK-1264: Enhanced lays the HD parchment over the camp's party table and frames the
    /// panel in stone; Classic keeps ENCAMP.SCX alone.</summary>
    public class EnhancedCampChromeTests {
        private GameObject _go;
        private bool _wasEnhanced;

        [SetUp] public void SetUp() => _wasEnhanced = GameOptions.Enhanced;

        [TearDown]
        public void TearDown() {
            GameOptions.Enhanced = _wasEnhanced;
            if (_go != null) Object.DestroyImmediate(_go);
        }

        private VisualElement Build(bool enhanced) {
            GameOptions.Enhanced = enhanced;
            _go = new GameObject("CampUnderTest");
            _go.SetActive(false);
            CampMenu camp = _go.AddComponent<CampMenu>();
            var stage = new VisualElement();
            stage.Add(new VisualElement { name = "BakCampBackdrop" });
            stage.Add(new VisualElement { name = "a-button" });
            typeof(CampMenu).GetMethod("BuildEnhancedChrome", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(camp, new object[] { stage, new Rect(65, 66, 1470, 606) });
            return stage;
        }

        [Test]
        public void EnhancedPutsTheParchmentOverTheTableBetweenTheBackdropAndTheButtons() {
            VisualElement stage = Build(enhanced: true);
            VisualElement chrome = stage.Q("BakCampEnhanced");
            Assert.IsNotNull(chrome);
            Assert.AreEqual(1, stage.IndexOf(chrome), "just over the backdrop, under the buttons");
            VisualElement table = chrome.Q(className: "enhanced-camp-table");
            Assert.AreEqual(CampPartyStats.TableBoxX, table.style.left.value.value);
            Assert.AreEqual(CampPartyStats.TableBoxWidth, table.style.width.value.value);
        }

        [Test]
        public void ClassicAddsNothing() {
            Assert.IsNull(Build(enhanced: false).Q("BakCampEnhanced"));
        }
    }
}
