namespace BakAgain.Tests.Editor.Core {
    using BakAgain.Core.Services;
    using BakAgain.Tests.Editor.Core.Fixtures;
    using Cysharp.Threading.Tasks;
    using NUnit.Framework;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;

    /// <summary>
    /// Save writes run off the main thread (TASK-1215), so two to the same slot could share its temp file:
    /// two quick bookmarks with the verify prompt off. They queue instead, and the slot holds one whole save.
    /// </summary>
    public class SaveWritesOneAtATimeTests {
        private string _root;

        [SetUp]
        public void SetUp() {
            _root = Path.Combine(Path.GetTempPath(), "savegate-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown() {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public async Task TwoWritesToOneSlotBothSucceedAndLeaveOneWholeSave() {
            var saves = new SaveGameDirectoryService(new NullLogger<SaveGameDirectoryService>()) { SaveRoot = _root };
            string path = Path.Combine(_root, "dir.G01", "SAVE00.GAM");
            byte[] first = Enumerable.Repeat((byte)1, 8 << 20).ToArray();
            byte[] second = Enumerable.Repeat((byte)2, 8 << 20).ToArray();

            (bool a, bool b) = await UniTask.WhenAll(saves.WriteSlotAsync(path, first), saves.WriteSlotAsync(path, second));

            Assert.That(a && b, "both writes report success");
            byte[] onDisk = File.ReadAllBytes(path);
            Assert.That(onDisk.SequenceEqual(first) || onDisk.SequenceEqual(second), "the slot holds one save, not a mix");
        }
    }
}
