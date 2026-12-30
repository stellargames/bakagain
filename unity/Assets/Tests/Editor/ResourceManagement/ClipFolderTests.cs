namespace BakAgain.Tests.Editor.ResourceManagement {
    using BakAgain.Core;
    using BakAgain.ResourceManagement;
    using BakAgain.Tests.TestSupport;
    using GameData.Mods;
    using NUnit.Framework;
    using System;
    using System.IO;
    using System.Linq;

    /// <summary>Which mod's <c>Clips/&lt;script&gt;/clips.json</c> a cutscene gets.</summary>
    [CheckExpectedLog]
    public class ClipFolderTests {
        private TempOverrideDirectory _dev;
        private EnhancedPrefsStash _enhanced;
        private string _mods;

        [SetUp]
        public void SetUp() {
            _dev = new TempOverrideDirectory();
            _enhanced = EnhancedPrefsStash.Take();
            GameOptions.Enhanced = true;
            _mods = Path.Combine(Path.GetTempPath(), "bakagain-mods-" + Guid.NewGuid().ToString("N"));
            ModLayers.Reset();
            ModLayers.ModsRootOverride = _mods;
        }

        [TearDown]
        public void TearDown() {
            ModLayers.Reset();
            if (Directory.Exists(_mods)) Directory.Delete(_mods, true);
            _enhanced.Restore();
            _dev.Dispose();
        }

        private string Mod(string id, string clipFolder) {
            string folder = Path.Combine(_mods, id);
            Directory.CreateDirectory(Path.Combine(folder, "Clips", clipFolder));
            File.WriteAllText(Path.Combine(folder, "mod.json"), $"{{\"schema\":1,\"id\":\"{id}\",\"name\":\"{id}\",\"version\":\"1.0.0\"}}");
            string list = Path.Combine(folder, "Clips", clipFolder, "clips.json");
            File.WriteAllText(list, "{}");
            return list;
        }

        private void Active(params (string Id, bool On)[] mods) {
            ModStateFile.Write(Path.Combine(_mods, "mods.json"), mods.Select(m => new ModStateEntry(m.Id, "1.0.0", m.On)));
            ModLayers.Initialize();
        }

        [Test]
        public void TheFolderIsFoundWhateverTheCase() {
            string list = Mod("one", "c11");
            Active(("one", true));
            Assert.AreEqual(list, OverrideResourceLocator.FindClipList("C11.TTM"));
            Assert.AreEqual(list, OverrideResourceLocator.FindClipList("C11"));
            Assert.IsNull(OverrideResourceLocator.FindClipList("C12.TTM"));
        }

        [Test]
        public void TheHighestModSuppliesThemAll() {
            Mod("low", "C11");
            string high = Mod("high", "C11");
            Active(("high", true), ("low", true));
            Assert.AreEqual(high, OverrideResourceLocator.FindClipList("C11.TTM"));
        }

        [Test]
        public void AModThatIsOffHasNoClips() {
            Mod("one", "C11");
            Active(("one", false));
            Assert.IsNull(OverrideResourceLocator.FindClipList("C11.TTM"));
        }
    }
}
