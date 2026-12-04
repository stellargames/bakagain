namespace BakAgain.Tests.PlayMode.UI {
    using System.Collections;
    using System.Reflection;
    using BakAgain.Core.Services;
    using BakAgain.UI;
    using BakAgain.UI.InputCore;
    using Cysharp.Threading.Tasks;
    using Microsoft.Extensions.Logging.Abstractions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>
    /// Once a restore has started, the Load screen takes no more presses. A second Enter while the first
    /// restore was still loading reached the busy GameFlow, which refused it, and the screen then logged
    /// "Restore failed" for a restore that went on to succeed. Same guard as the Save screen
    /// (<see cref="SaveRefusesASecondPressTests"/>).
    /// </summary>
    public class RestoreRefusesASecondPressTests {
        private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
        private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;

        private GameObject _go;
        private string _lastDirectory, _lastGame;

        [SetUp]
        public void SetUp() {
            // DoRestore records the picked pair in the dialogs' shared memory; put it back afterwards.
            _lastDirectory = (string)typeof(SaveLoadMenuBase).GetField("s_lastDirectory", Static).GetValue(null);
            _lastGame = (string)typeof(SaveLoadMenuBase).GetField("s_lastGame", Static).GetValue(null);
        }

        [TearDown]
        public void TearDown() {
            Object.Destroy(_go);
            typeof(SaveLoadMenuBase).GetField("s_lastDirectory", Static).SetValue(null, _lastDirectory);
            typeof(SaveLoadMenuBase).GetField("s_lastGame", Static).SetValue(null, _lastGame);
        }

        [UnityTest]
        public IEnumerator ASecondRestoreWhileOneLoads_IsIgnored() => UniTask.ToCoroutine(async () => {
            _go = new GameObject("LoadGameMenu");
            _go.SetActive(false); // no Awake/OnEnable: the screen is driven through its input seam only
            var screen = _go.AddComponent<LoadGameMenu>();
            var flow = new HeldFlow();
            typeof(LoadGameMenu).GetField("_flow", Instance).SetValue(screen, flow);
            typeof(LoadGameMenu).GetField("_logger", Instance).SetValue(screen, NullLogger.Instance);
            var slot = new SaveSlotInfo { FileName = "SAVE01.GAM", FullPath = "/no/such/dir/SAVE01.GAM", DisplayName = "t", IsValid = true };
            typeof(SaveLoadMenuBase).GetField("_slots", Instance).SetValue(screen, new[] { slot });
            typeof(SaveLoadMenuBase).GetField("_selectedSlot", Instance).SetValue(screen, 0);
            var input = (IScreenInput)screen;

            input.OnSubmit();
            input.OnSubmit();
            Assert.That(flow.Calls, Is.EqualTo(1), "a second Restore while the first loads is ignored");

            flow.Finish(false);
            await UniTask.Yield();
            input.OnSubmit();
            Assert.That(flow.Calls, Is.EqualTo(2), "once the first restore is over, Restore works again");
            flow.Finish(false);
            await UniTask.Yield();
        });

        /// <summary>A flow whose LoadSave stays pending until <see cref="Finish"/>.</summary>
        private sealed class HeldFlow : IGameFlow {
            public int Calls;
            private UniTaskCompletionSource<bool> _pending;

            public void Finish(bool ok) => _pending.TrySetResult(ok);

            public UniTask<bool> LoadSave(string path) {
                Calls++;
                _pending = new UniTaskCompletionSource<bool>();
                return _pending.Task;
            }

            public bool Busy => _pending != null && !_pending.Task.Status.IsCompleted();
            public UniTask Boot() => UniTask.CompletedTask;
            public UniTask ShowMainMenu() => UniTask.CompletedTask;
            public UniTask StartNewGame(bool playChapterScenes = true) => UniTask.CompletedTask;
            public UniTask GoToChapter(int chapter) => UniTask.CompletedTask;
            public UniTask EnterWorld() => UniTask.CompletedTask;
            public UniTask<GameData.Resources.Location.ZoneTransitionKind> TransitionTo(GameData.Resources.Location.Location destination) => UniTask.FromResult(default(GameData.Resources.Location.ZoneTransitionKind));
        }
    }
}
