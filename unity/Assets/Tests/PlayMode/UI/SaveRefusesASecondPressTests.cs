namespace BakAgain.Tests.PlayMode.UI {
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using System.Text.RegularExpressions;
    using BakAgain.Core.Services;
    using BakAgain.ResourceManagement.Loaders;
    using BakAgain.Tests.PlayMode.UI.Inventory;
    using BakAgain.Tests.TestSupport;
    using BakAgain.UI;
    using BakAgain.UI.InputCore;
    using Cysharp.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;

    /// <summary>
    /// TASK-1176: once a save has started, the Save screen takes no more presses. A second Save (a double
    /// click) or a Cancel while the first is still running used to run again — on success each run fires
    /// <c>Saved</c> (Pop(2)) and the second popped the travel screen, leaving no screen at all. The original's
    /// save blocks, so no second press can arrive (UI_showMainMenu @0x6de78).
    /// <para>The test scene has no session, so the real save fails and shows dialog 150; the fake dialog
    /// manager holds that dialog open, which is the window the second press falls in.</para>
    /// </summary>
    [RequiresShippedGameData]
    public class SaveRefusesASecondPressTests {
        private const int ButtonSave = 193;
        private const int ButtonCancel = 192;
        private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;

        private static readonly FieldInfo SavesField = typeof(SaveLoadMenuBase).GetField("_saves", Instance);
        private static readonly FieldInfo NavigatorField = typeof(SaveLoadMenuBase).GetField("_navigator", Instance);
        private static readonly FieldInfo DialogsField = typeof(SaveGameMenu).GetField("_dialogManager", Instance);
        private static readonly FieldInfo TextField = typeof(SaveGameMenu).GetField("_text", Instance);
        private static readonly FieldInfo SavingField = typeof(SaveGameMenu).GetField("_saving", Instance);

        private SaveGameMenu _screen;
        private object _realSaves, _realNavigator, _realDialogs;

        [TearDown]
        public void TearDown() {
            if (_screen != null) {
                _screen.gameObject.SetActive(false);
                SavesField.SetValue(_screen, _realSaves);
                NavigatorField.SetValue(_screen, _realNavigator);
                DialogsField.SetValue(_screen, _realDialogs);
            }
        }

        [UnityTest]
        public IEnumerator ASecondSaveOrACancelWhileASaveRuns_IsIgnored() => UniTask.ToCoroutine(async () => {
            var scope = Object.FindAnyObjectByType<VContainer.Unity.LifetimeScope>();
            Assert.IsNotNull(scope, "the test scene's container");
            _screen = (SaveGameMenu)scope.Container.Resolve(typeof(SaveGameMenu));
            if (_screen.gameObject.activeSelf) {
                _screen.gameObject.SetActive(false);
            }
            _realSaves = SavesField.GetValue(_screen);
            _realNavigator = NavigatorField.GetValue(_screen);
            _realDialogs = DialogsField.GetValue(_screen);
            var nav = new NoOpNavigator();
            var dialogs = new HoldingDialogs();
            SavesField.SetValue(_screen, new OneDirectory());
            NavigatorField.SetValue(_screen, nav);
            DialogsField.SetValue(_screen, dialogs);

            await OpenAsync();
            var input = (IScreenInput)_screen;
            using var failed = ExpectedLog.CaptureAll(new Regex("Save failed for 't1176'|SaveAsync: no active session"));

            _screen.PrimaryAction(ButtonSave);
            Assert.That(dialogs.Shown, Is.EqualTo(new[] { 150 }), "the first press ran the save (no session: dialog 150)");
            _screen.PrimaryAction(ButtonSave);
            input.OnSubmit();
            _screen.PrimaryAction(ButtonCancel);
            input.OnCancel();
            Assert.That(dialogs.Shown, Is.EqualTo(new[] { 150 }), "a second Save while the first runs is ignored");
            Assert.That(nav.Pops, Is.EqualTo(0), "a Cancel while the save runs does not close the screen");
            Assert.That(failed.Lines.Count, Is.EqualTo(2), "one save attempt: " + string.Join(" | ", failed.Lines));

            // The failure dismissed, the screen takes a Save again.
            dialogs.Release();
            await UniTask.Yield();
            _screen.PrimaryAction(ButtonSave);
            Assert.That(dialogs.Shown, Is.EqualTo(new[] { 150, 150 }), "after the failure a new Save is accepted");
            dialogs.Release();
            await UniTask.Yield();
            _screen.PrimaryAction(ButtonCancel);
            Assert.That(nav.Pops, Is.EqualTo(1), "and Cancel closes it again");

            // A successful save leaves the guard set (the screen is leaving); the next open clears it.
            SavingField.SetValue(_screen, true);
            _screen.gameObject.SetActive(false);
            await OpenAsync();
            _screen.PrimaryAction(ButtonSave);
            Assert.That(dialogs.Shown, Is.EqualTo(new[] { 150, 150, 150 }), "a reopened screen accepts Save");
            dialogs.Release();
            await UniTask.Yield();
        });

        /// <summary>The name boxes are 15 VGA rows tall; the text starts 3 columns and 2 rows in, its
        /// highlight 2 and 2, 11 rows tall (dlgwidget_draw_text_input_widget @0x47463).</summary>
        [UnityTest]
        public IEnumerator TheNameBoxesHaveTheOriginalsSizeAndInsets() => UniTask.ToCoroutine(async () => {
            var scope = Object.FindAnyObjectByType<VContainer.Unity.LifetimeScope>();
            Assert.IsNotNull(scope, "the test scene's container");
            _screen = (SaveGameMenu)scope.Container.Resolve(typeof(SaveGameMenu));
            if (_screen.gameObject.activeSelf) {
                _screen.gameObject.SetActive(false);
            }
            _realSaves = SavesField.GetValue(_screen);
            _realNavigator = NavigatorField.GetValue(_screen);
            _realDialogs = DialogsField.GetValue(_screen);
            SavesField.SetValue(_screen, new OneDirectory());

            await OpenAsync();
            await UniTask.DelayFrame(3);
            VisualElement root = _screen.GetComponent<UIDocument>().rootVisualElement;
            VisualElement box = root.Q("in-field-1"), text = box.Q(className: "menu-input-text"), mark = box.Q("in-field-1-selection");
            Assert.That(box.layout.height, Is.EqualTo(90f).Within(1f), "15 rows");
            Assert.That(text.layout.position, Is.EqualTo(new Vector2(15f, 12f)).Using<Vector2>((a, b) => (a - b).magnitude < 1.5f ? 0 : 1), "the text's corner");
            Assert.That(mark.layout.y, Is.EqualTo(12f).Within(1f));
            Assert.That(mark.layout.height, Is.EqualTo(66f).Within(1f), "11 rows");
        });

        /// <summary>TASK-1185: a save that THROWS (here a new directory the disk refuses) escaped the
        /// async void press handler: no dialog, and the guard stayed set, so Save was dead until the screen
        /// was reopened. The original shows its line and keeps the screen (dialog_SaveGame @0x6e7e8).</summary>
        [UnityTest]
        public IEnumerator ASaveThatThrows_ShowsTheFailureLineAndKeepsTheScreen() => UniTask.ToCoroutine(async () => {
            var scope = Object.FindAnyObjectByType<VContainer.Unity.LifetimeScope>();
            Assert.IsNotNull(scope, "the test scene's container");
            _screen = (SaveGameMenu)scope.Container.Resolve(typeof(SaveGameMenu));
            if (_screen.gameObject.activeSelf) {
                _screen.gameObject.SetActive(false);
            }
            _realSaves = SavesField.GetValue(_screen);
            _realNavigator = NavigatorField.GetValue(_screen);
            _realDialogs = DialogsField.GetValue(_screen);
            var nav = new NoOpNavigator();
            var dialogs = new HoldingDialogs();
            SavesField.SetValue(_screen, new OneDirectory { CreateFails = new System.UnauthorizedAccessException("read-only") });
            NavigatorField.SetValue(_screen, nav);
            DialogsField.SetValue(_screen, dialogs);

            await OpenAsync("NEWDIR");
            using var failed = ExpectedLog.CaptureAll(new Regex("read-only"));

            _screen.PrimaryAction(ButtonSave);
            await UniTask.Yield();
            Assert.That(dialogs.Shown, Is.EqualTo(new[] { 150 }), "the failure line is shown");
            Assert.That(nav.Pops, Is.EqualTo(0), "the screen stays");
            dialogs.Release();
            await UniTask.Yield();
            _screen.PrimaryAction(ButtonSave);
            await UniTask.Yield();
            Assert.That(dialogs.Shown, Is.EqualTo(new[] { 150, 150 }), "and takes a Save again");
            dialogs.Release();
            await UniTask.Yield();
            Assert.That(failed.Lines.Count, Is.EqualTo(2), "each failure logged once: " + string.Join(" | ", failed.Lines));
        });

        /// <summary>TASK-1185: a new directory the disk refuses is "could not be created" (148), not
        /// "no more slots" (147), which is only for when every number is taken (dialog_SaveGame @0x6e7e8).</summary>
        [UnityTest]
        public IEnumerator ADirectoryTheDiskRefuses_SaysSoAndNotThatTheSlotsAreFull() => UniTask.ToCoroutine(async () => {
            var scope = Object.FindAnyObjectByType<VContainer.Unity.LifetimeScope>();
            Assert.IsNotNull(scope, "the test scene's container");
            _screen = (SaveGameMenu)scope.Container.Resolve(typeof(SaveGameMenu));
            if (_screen.gameObject.activeSelf) {
                _screen.gameObject.SetActive(false);
            }
            _realSaves = SavesField.GetValue(_screen);
            _realNavigator = NavigatorField.GetValue(_screen);
            _realDialogs = DialogsField.GetValue(_screen);
            var dialogs = new HoldingDialogs();
            var saves = new OneDirectory { FreeDirectoryNumber = 2 };
            SavesField.SetValue(_screen, saves);
            NavigatorField.SetValue(_screen, new NoOpNavigator());
            DialogsField.SetValue(_screen, dialogs);

            await OpenAsync("NEWDIR");
            _screen.PrimaryAction(ButtonSave);
            await UniTask.Yield();
            Assert.That(dialogs.Shown, Is.EqualTo(new[] { 148 }), "a free number and a failed mkdir: 148");
            dialogs.Release();
            await UniTask.Yield();

            saves.FreeDirectoryNumber = -1;
            _screen.PrimaryAction(ButtonSave);
            await UniTask.Yield();
            Assert.That(dialogs.Shown, Is.EqualTo(new[] { 148, 147 }), "no free number: 147");
            dialogs.Release();
            await UniTask.Yield();
        });

        /// <summary>TASK-1177 row 5: both boxes lose their trailing spaces before any check, as the original's
        /// dlgwidget_dialog_rstrip_widgets does (@0x46fcb, called at the original's dialog_SaveGame @0x6e7e8): "Day3 " overwrites
        /// "Day3", an all-spaces name is "no file name" (151), and a leading space is not trimmed, so the directory
        /// name fails the format check (146; the original's validator forbids ' ', the original's checkDirectoryName @0x6f949).</summary>
        [UnityTest]
        public IEnumerator TrailingSpacesAreStripped_ALeadingSpaceIsRefused() => UniTask.ToCoroutine(async () => {
            var scope = Object.FindAnyObjectByType<VContainer.Unity.LifetimeScope>();
            Assert.IsNotNull(scope, "the test scene's container");
            _screen = (SaveGameMenu)scope.Container.Resolve(typeof(SaveGameMenu));
            if (_screen.gameObject.activeSelf) {
                _screen.gameObject.SetActive(false);
            }
            _realSaves = SavesField.GetValue(_screen);
            _realNavigator = NavigatorField.GetValue(_screen);
            _realDialogs = DialogsField.GetValue(_screen);
            var dialogs = new HoldingDialogs();
            var saves = new OneDirectory();
            saves.Slots.Add(new SaveSlotInfo { FileName = "SAVE05.GAM", DisplayName = "Day3", SlotIndex = 5, IsValid = true });
            SavesField.SetValue(_screen, saves);
            NavigatorField.SetValue(_screen, new NoOpNavigator());
            DialogsField.SetValue(_screen, dialogs);
            var text = (string[])TextField.GetValue(_screen);

            await OpenAsync();
            text[0] = "D0  ";
            text[1] = "Day3 ";
            using (var failed = ExpectedLog.CaptureAll(new Regex("Save failed for|SaveAsync: no active session"))) {
                _screen.PrimaryAction(ButtonSave);
                await UniTask.Yield();
                Assert.That(string.Join(" | ", failed.Lines), Does.Contain("Save failed for 'Day3' (dir 'D0.G01', slot 5)"),
                    "'Day3 ' is 'Day3': its slot is overwritten, not a new one taken");
            }
            dialogs.Release();
            await UniTask.Yield();

            text[0] = "D0";
            text[1] = "   ";
            _screen.PrimaryAction(ButtonSave);
            await UniTask.Yield();
            Assert.That(dialogs.Shown[dialogs.Shown.Count - 1], Is.EqualTo(151), "an all-spaces name is no name");
            dialogs.Release();
            await UniTask.Yield();

            text[0] = " D0";
            text[1] = "Day3";
            _screen.PrimaryAction(ButtonSave);
            await UniTask.Yield();
            Assert.That(dialogs.Shown[dialogs.Shown.Count - 1], Is.EqualTo(146), "a leading space is not a valid directory name");
            dialogs.Release();
            await UniTask.Yield();
        });

        private async UniTask OpenAsync(string dir = "D0") {
            await _screen.ShowAsync(fade: false);
            var loader = _screen.GetComponent<UserInterfaceLoader>();
            float deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline && !loader.IsBuilt) {
                await UniTask.Yield();
            }
            await UniTask.Yield();
            var text = (string[])TextField.GetValue(_screen);
            text[0] = dir;
            text[1] = "t1176";
        }

        /// <summary>Holds every ShowById open until <see cref="Release"/>, recording the ids.</summary>
        private sealed class HoldingDialogs : NoOpDialogs {
            public readonly List<int> Shown = new();
            private UniTaskCompletionSource<int> _open;

            public override UniTask<int> ShowById(int id, System.Threading.CancellationToken ct = default) {
                Shown.Add(id);
                _open = new UniTaskCompletionSource<int>();
                return _open.Task;
            }

            public void Release() => _open?.TrySetResult(DialogManager.NoDialogResult);
        }

        /// <summary>One empty directory, D0, with room for a game.</summary>
        private sealed class OneDirectory : ISaveGameDirectoryService {
            public string SaveRoot => Path.Combine(Path.GetTempPath(), "t1176-none");
            public UniTask EnsureRootAsync() => UniTask.CompletedTask;
            public UniTask<string> EnsureDefaultDirectoryAsync() => UniTask.FromResult("D0.G01");
            public int LowestFreeSlotIndex(string directoryName) => 1;
            public int FreeDirectoryNumber = -1;
            public int LowestFreeDirectoryNumber() => FreeDirectoryNumber;
            public System.Exception CreateFails;

            public UniTask<string> CreateDirectoryAsync(string baseName) =>
                CreateFails != null ? UniTask.FromException<string>(CreateFails) : UniTask.FromResult<string>(null);
            public bool IsValidDirectoryName(string name) => name.Length > 0 && System.Linq.Enumerable.All(name, char.IsLetterOrDigit);

            public UniTask<IReadOnlyList<SaveDirectoryInfo>> ListDirectoriesAsync() =>
                UniTask.FromResult<IReadOnlyList<SaveDirectoryInfo>>(new List<SaveDirectoryInfo> {
                    new SaveDirectoryInfo { Name = "D0.G01", DisplayName = "D0", Number = 1 },
                });

            public readonly List<SaveSlotInfo> Slots = new();

            public UniTask<IReadOnlyList<SaveSlotInfo>> ListSlotsAsync(string directoryName) =>
                UniTask.FromResult<IReadOnlyList<SaveSlotInfo>>(Slots);

            public UniTask<string> EnsureDirectoryAsync(string directoryName) => UniTask.FromResult<string>(null);
            public string SlotFullPath(string directoryName, int slotIndex) => null;
            public UniTask<bool> WriteSlotAsync(string fullPath, byte[] bytes) => UniTask.FromResult(false);
            public UniTask DeleteSlotAsync(string fullPath) => UniTask.CompletedTask;
            public UniTask DeleteDirectoryAsync(string directoryName) => UniTask.CompletedTask;
        }
    }
}
