namespace BakAgain.UI {
    using BakAgain.Core;
    using BakAgain.Core.States;
    using BakAgain.ResourceManagement;
    using Cysharp.Threading.Tasks;
    using System;
    using UnityEngine;
    using VContainer;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    /// <summary>
    /// Contents (table-of-contents) screen controller. Exit is a normal REQ button; chapter marking +
    /// clicking is delegated to <see cref="ContentsChapterOverlay"/> (the REQ chapter TextButtons are
    /// Visible=false/unpickable). A reached-chapter click runs the <see cref="Core.Services.ChapterScenesPlayer"/>
    /// (Full = re-watch all the chapter's scenes); the player pushes the cutscene/book screens over this
    /// one and pops them, so this screen is simply re-shown afterward. A navigator-managed screen:
    /// pushed by <see cref="MenuActionHandler"/>; Exit pops.
    /// </summary>
    [RequireComponent(typeof(ContentsChapterOverlay))]
    public class ContentsMenu : BakAgain.UI.Navigation.ScreenBase, IActionHandler {
        private const int ButtonExit = 1;
        private const int HelpExit = 330;

        private ILogger _logger;
        private IDialogManager _dialogManager;
        private GameSession _session;
        private BakAgain.Core.Services.ChapterScenesPlayer _scenesPlayer;
        private BakAgain.UI.Navigation.IScreenNavigator _navigator;
        private BakAgain.Core.Services.ISaveGameDirectoryService _saves;
        private ContentsChapterOverlay _overlay;
        private int _highestChapter = 1;

        private void Awake() {
            _logger = LogManager.LoggerFactory.CreateLogger<ContentsMenu>();
            _overlay = GetComponent<ContentsChapterOverlay>();
        }

        [Inject]
        public void Construct(IDialogManager dialogManager, GameSession session,
            BakAgain.Core.Services.ChapterScenesPlayer scenesPlayer, IResourceProviderService resources,
            BakAgain.UI.Navigation.IScreenNavigator navigator,
            BakAgain.Core.Services.ISaveGameDirectoryService saves) {
            _dialogManager = dialogManager ?? throw new ArgumentNullException(nameof(dialogManager));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _scenesPlayer = scenesPlayer ?? throw new ArgumentNullException(nameof(scenesPlayer));
            _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
            _saves = saves ?? throw new ArgumentNullException(nameof(saves));
            // Resolve + supply the sibling overlay here (it is not [Inject]-ed itself). VContainer
            // injects this prefab while it is still INACTIVE (the Contents screen starts hidden), so
            // Awake — which also sets _overlay — has NOT run yet at Construct time. GetComponent works
            // on an inactive GameObject, so resolve it here rather than relying on Awake having run.
            _overlay = GetComponent<ContentsChapterOverlay>();
            _overlay.Init(resources ?? throw new ArgumentNullException(nameof(resources)));
        }

        private void OnEnable() => _overlay.ChapterClicked += OnChapterClicked;
        private void OnDisable() => _overlay.ChapterClicked -= OnChapterClicked;

        // Mark reached chapters before the panel shows (the overlay draws on enable).
        protected override async UniTask OnBeforeShowAsync() {
            _highestChapter = await HighestChapterAsync();
            _overlay.Configure(_highestChapter);
        }

        // The saves of the current directory decide it, as in the original (saveMenu_scanHighestSlot @0x6fe2e): the one this
        // game was loaded from or saved to, else the first listed, which is the one the original picks at
        // boot (loadSaveMenu @0x6ff72).
        private async UniTask<int> HighestChapterAsync() {
            int playing = _session.IsActive ? _session.Chapter : 0;
            string directory = _session.HasSaveLocation ? _session.CurrentSaveDirectory : null;
            if (directory == null) {
                var directories = await _saves.ListDirectoriesAsync();
                directory = directories.Count > 0 ? directories[0].Name : null;
            }
            if (directory == null) {
                return GameData.Resources.GameState.ContentsProgress.HighestChapter(Array.Empty<int>(), false, playing);
            }
            var slots = await _saves.ListSlotsAsync(directory);
            bool finished = System.IO.File.Exists(
                _saves.SlotFullPath(directory, GameData.Resources.GameState.ContentsProgress.FinishedGameSlot));
            return GameData.Resources.GameState.ContentsProgress.HighestChapter(
                System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(slots, s => s.SlotIndex <= 20), s => s.ChapterNumber),
                finished, playing); // SAVE00..20 only (saveMenu_readSaveTitle @0x7015e)
        }

        private void Close() => _navigator.Pop().Forget();

        public void PrimaryAction(int actionId) {
            if (actionId == ButtonExit) {
                Close();
            } else {
                _logger.LogDebug("Unhandled contents action {ActionId}", actionId);
            }
        }

        public async Awaitable SecondaryAction(int actionId) {
            // Exit has help 330; chapter click areas raise help 329 via their own right-click (below).
            if (actionId == ButtonExit) {
                await _dialogManager.ShowById(HelpExit).AsTask();
            }
        }

        // A reached chapter was clicked: replay its scenes via the awaited player. The player pushes
        // the cutscene/book screens over this one and pops them when done — Contents (and whatever
        // is beneath it) is simply re-shown by the navigator; no state round-trip, no continuation.
        private void OnChapterClicked(int chapter) {
            // Faithful to showTableOfContents @ 0x210aa: always replay the chapter's start (intro +
            // start book = part 1); replay the end scenes (part 2) ONLY once you've moved PAST that
            // chapter. The original calls playChapterAnimationsAndBook(N, 1) unconditionally and adds
            // (N, 2) only when currentChapter > N — so the chapter you're still in shows just its start.
            ChapterScenesMode mode = _highestChapter > chapter
                ? ChapterScenesMode.Full        // past chapter: intro + start + end
                : ChapterScenesMode.StartOnly;   // current chapter: intro + start only
            _scenesPlayer.PlayAsync(chapter, mode).Forget();
        }
    }
}
