namespace BakAgain.Tests.PlayMode.UI.Inventory {
    using System.Collections;
    using System.Collections.Generic;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Data;
    using NUnit.Framework;
    using UnityEngine.TestTools;

    /// <summary>
    /// The bookmark button in the original's saveMenu_writeBookmark @0x6fbad order (TASK-752). Measured on c740.G01/SAVE01: the
    /// original asked "Left click to save Bookmark file. Right click to cancel."; the port wrote the
    /// file and then said "The Bookmark could not be saved!".
    /// </summary>
    public class BookmarkFlowTests {
        private sealed class Recording : NoOpDialogs {
            public readonly List<string> Calls = new();
            public bool Accept;
            public override UniTask<int> ShowById(int id, System.Threading.CancellationToken ct = default) {
                Calls.Add("show " + id);
                return UniTask.FromResult(0);
            }
            public override UniTask<bool> ShowAcceptOrCancelById(int id, System.Threading.CancellationToken ct = default) {
                Calls.Add("ask " + id);
                return UniTask.FromResult(Accept);
            }
            public override UniTask<GameData.Resources.Dialog.DialogPlay> ResolveById(int id,
                System.Threading.CancellationToken ct = default) {
                Calls.Add("display " + id);
                return UniTask.FromResult<GameData.Resources.Dialog.DialogPlay>(null);
            }
        }

        [UnityTest]
        public IEnumerator AGoodWriteIsSilent_AfterTheVerifyPrompt() => UniTask.ToCoroutine(async () => {
            var d = new Recording { Accept = true };
            bool wrote = false;
            await BakAgain.UI.InGame.InGameScreen.SaveBookmarkFlow(d, true, true, () => { wrote = true; return UniTask.FromResult(true); });
            Assert.IsTrue(wrote);
            CollectionAssert.AreEqual(new[] { "ask " + 0x14c, "display " + 0x14e }, d.Calls);
        });

        [UnityTest]
        public IEnumerator OnlyAFailedWriteSaysSo() => UniTask.ToCoroutine(async () => {
            var d = new Recording { Accept = true };
            await BakAgain.UI.InGame.InGameScreen.SaveBookmarkFlow(d, true, true, () => UniTask.FromResult(false));
            CollectionAssert.AreEqual(new[] { "ask " + 0x14c, "display " + 0x14e, "show " + 0x90 }, d.Calls);
        });

        [UnityTest]
        public IEnumerator DecliningTheVerifyPromptWritesNothing() => UniTask.ToCoroutine(async () => {
            var d = new Recording { Accept = false };
            bool wrote = false;
            await BakAgain.UI.InGame.InGameScreen.SaveBookmarkFlow(d, true, true, () => { wrote = true; return UniTask.FromResult(true); });
            Assert.IsFalse(wrote);
            CollectionAssert.AreEqual(new[] { "ask " + 0x14c, "show " + 0x14d }, d.Calls);
        });

        /// <summary>TASK-1177 row 11: resource.cfg's "bookmarkverify = 0" skips the prompt (saveMenu_writeBookmark @0x6fbad tests
        /// bool_bookmarkverify, the original's LoadConfig @0x43a40): the bookmark is written at once, silently.</summary>
        [UnityTest]
        public IEnumerator VerifyOff_WritesWithoutAsking() => UniTask.ToCoroutine(async () => {
            var d = new Recording { Accept = false };
            bool wrote = false;
            await BakAgain.UI.InGame.InGameScreen.SaveBookmarkFlow(d, true, false, () => { wrote = true; return UniTask.FromResult(true); });
            Assert.IsTrue(wrote);
            CollectionAssert.IsEmpty(d.Calls);
        });

        [UnityTest]
        public IEnumerator NoDirectoryRefusesBeforeAsking() => UniTask.ToCoroutine(async () => {
            var d = new Recording { Accept = true };
            await BakAgain.UI.InGame.InGameScreen.SaveBookmarkFlow(d, false, true, () => UniTask.FromResult(true));
            CollectionAssert.AreEqual(new[] { "show " + BookmarkSave.NoSlotDialog }, d.Calls);
        });
    }
}
