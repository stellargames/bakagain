namespace BakAgain.Tests.PlayMode.UI {
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using BakAgain.Core;
    using BakAgain.Core.Services;
    using BakAgain.Tests.Editor.World;
    using BakAgain.Tests.TestSupport;
    using BakAgain.UI;
    using BakAgain.UI.InputCore;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Content;
    using GameData.Resources.Dialog;
    using GameData.Resources.Dialog.Actions;
    using GameData.Resources.Dialog.Branches;
    using GameData.Resources.Location;
    using Microsoft.Extensions.Logging.Abstractions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;

    /// <summary>
    /// A page whose play queued a location scene stays drawn when the play ends (TASK-1110 row 4).
    /// Krondor's sewer stairs: "They made their way out of the reeking blackness..." is up in the original
    /// through the old song's fade, until the scene's own fade covers it (GDS_RunScene @0x4de9d; the world loop
    /// runs the queued scene before it next draws, the original's MainGameLoop @0x6c1da). The port tore the page down and showed
    /// the sewer for the 1.5 s fade.
    /// </summary>
    public class DialogPageBeforeAQueuedSceneTests {
        private const int DialogId = 2300099;

        private GameObject _go;
        private PanelSettings _panelSettings;

        [TearDown]
        public void TearDown() {
            if (_go != null) Object.DestroyImmediate(_go);
            if (_panelSettings != null) Object.DestroyImmediate(_panelSettings);
        }

        [UnityTest]
        [RequiresShippedGameData] // the dialog draws with OPTIONS.PAL
        public IEnumerator ThePageStaysDrawnOnlyWhenASceneIsQueued([Values(true, false)] bool sceneQueued) {
            var stack = new InputLayerStack();
            _go = new GameObject("DialogPageBeforeAQueuedSceneUnderTest");
            var document = _go.AddComponent<UIDocument>();
            _panelSettings = TestPanelSettings.Create();
            document.panelSettings = _panelSettings;
            document.sortingOrder = 10;
            var session = new GameSession();
            var teleport = new PendingTeleport();
            var executor = new DialogExecutor(NullLogger<DialogExecutor>.Instance, session, clock: null,
                provider: null, teleport: teleport);
            executor.UseResourceLoader(new OneDialogLoader(Page()));
            var manager = _go.AddComponent<DialogManager>();
            manager.Construct(cursorManager: null, stack: stack, menuSound: null,
                gameSession: session, executor: executor, preferences: new FakePreferencesService());
            // What the page's own teleport action leaves behind: a destination naming GDS2E, or one with none.
            teleport.Queue(new TeleportDestination {
                Location = new Location(), GdsNumber = sceneQueued ? 2 : 0, GdsLetter = 5, Id = 18,
            });

            UniTask<int> play = manager.ShowById(DialogId);
            float deadline = Time.realtimeSinceStartup + 10f;
            IInputLayer pressed = null;
            while (play.Status == UniTaskStatus.Pending) {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "the page never ended");
                if (stack.Top != null && !ReferenceEquals(stack.Top, pressed)) {
                    pressed = stack.Top;
                    stack.DispatchIntent(UiIntent.Activate());
                }
                yield return null;
            }
            yield return null;

            Assert.AreEqual(sceneQueued, Panel(manager) != null && _go.activeSelf,
                sceneQueued ? "the page waits for the scene's fade" : "a page with no scene after it goes");
            manager.ClearDialog();
        }

        private static VisualElement Panel(DialogManager manager) => (VisualElement)typeof(DialogManager)
            .GetField("_activePanel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(manager);

        private static Dialog Page() {
            var page = new DialogEntry {
                Offset = 100, Id = DialogId, Text = "They made their way out of the reeking blackness...",
                Actions = new List<DialogActionBase>(),
                Branches = new List<DialogBranchBase>(),
            };
            var dialog = new Dialog("dial_z23");
            dialog.Entries.Add(page);
            page.Key = ContentKey.ForBase("ddx:dial_z23", page.Offset);
            return dialog;
        }

        private sealed class OneDialogLoader : IDialogResourceLoader {
            private readonly Dialog _dialog;

            public OneDialogLoader(Dialog dialog) {
                _dialog = dialog;
            }

            public UniTask<Dialog> LoadDialogAsync(int dialogId) => UniTask.FromResult(_dialog);

            public UniTask<TeleportDestinationSet> GetTeleportDestinationsAsync() =>
                UniTask.FromResult(new TeleportDestinationSet("TELEPORT.DAT"));
        }
    }
}
