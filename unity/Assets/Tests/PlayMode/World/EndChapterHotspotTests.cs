namespace BakAgain.Tests.PlayMode.World {
    using BakAgain.Core;
    using BakAgain.World.Scenes;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Scene;
    using NUnit.Framework;
    using System.Reflection;
    using UnityEngine;

    /// <summary>
    /// What the chapter-ending hotspot does.
    /// </summary>
    /// <remarks>
    /// <b>Action code 15 raises the world-loop exit request; leaving the scene is only the second
    /// half.</b> the original's <c>GDS_RunScene</c> @0x4de9d is two lines — <c>global_30017 = 1; exitFlag = 1;</c>
    /// — and the port had the exit without the request, so the click read as an ordinary way out
    /// and the chapter never turned.
    ///
    /// <para><b>GDS6A is the only scene in the shipped data carrying code 15</b>, and its
    /// <c>ActionDialogId</c> is 0, so there is no dialog behind it that could raise the request
    /// instead. If this arm does not write it, nothing does — which is why the omission was
    /// invisible: every other chapter transition comes from a dialog action.</para>
    /// </remarks>
    [TestFixture]
    public class EndChapterHotspotTests {
        private GameObject _go;
        private GameSession _session;
        private LocationScreen _screen;

        [SetUp]
        public void SetUp() {
            _go = new GameObject("EndChapterHotspotUnderTest");
            _screen = _go.AddComponent<LocationScreen>();
            _session = new GameSession();
            // Only the session matters to this arm; the rest of the screen's collaborators are not
            // reached before it returns.
            _screen.Construct(null, null, _session, null, null, null, null, null, null, null);
        }

        [TearDown]
        public void TearDown() {
            if (_go != null) { Object.DestroyImmediate(_go); }
        }

        [Test]
        public void SceneDescription_UsesTheSceneItIsGiven_NotTheBoundOne() {
            // The entry animation's hold fires before ShowHotspotsAsync binds the screen, so a
            // description that reads _scene describes the location the party just LEFT: arriving in
            // Romney printed LaMut's text over Romney's square (2026-09-09). Passing null must still
            // fall back to the bound scene, which the two in-scene callers rely on.
            var dialogs = new ResolveRecordingDialogs();
            _screen.Construct(dialogs, null, _session, null, null, null, null, null, null, null);

            _screen.ShowSceneDescriptionAsync(new GdsScene("GDSTEST.DAT") { SceneDialogId = 4242 }).Forget();

            Assert.That(dialogs.LastResolved, Is.EqualTo(4242));
        }

        /// <summary>Records the id the description asked for; nothing else is reached.</summary>
        private sealed class ResolveRecordingDialogs : ClearCountingDialogs {
            public int LastResolved { get; private set; } = -1;
            public override UniTask<GameData.Resources.Dialog.DialogPlay> ResolveById(int id,
                System.Threading.CancellationToken cancellationToken = default) {
                LastResolved = id;
                return UniTask.FromResult<GameData.Resources.Dialog.DialogPlay>(null);
            }
        }

        [Test]
        public void SceneDescription_LetsClicksThroughToTheHotspotsBeneathIt() {
            // The original paints the description into the scene (gds_drawExamineTextInScene @0x4dbcb); the hotspots under
            // it stay live. GDS6A's exit is a code-3 hotspot over the WHOLE text strip (y 684-1182),
            // and the pickable panel swallowed every click on it: arriving in Romney at chapter 3,
            // the party could not leave.
            var dialogs = new DescribingDialogs();
            _screen.Construct(dialogs, null, _session, null, null, null, null, null, null, null);

            _screen.ShowSceneDescriptionAsync(new GdsScene("GDSTEST.DAT") { SceneDialogId = 4242 }).Forget();

            Assert.That(dialogs.ClickThrough, Is.EqualTo(1));
        }

        private sealed class DescribingDialogs : ClearCountingDialogs {
            public override UniTask<GameData.Resources.Dialog.DialogPlay> ResolveById(int id,
                System.Threading.CancellationToken cancellationToken = default) =>
                UniTask.FromResult(new GameData.Resources.Dialog.DialogPlay(
                    new GameData.Resources.Dialog.DialogEntry { Text = "Known as the City of Guilds" },
                    null, null));
        }

        [Test]
        public void ClearDescription_TakesTheDescriptionPanelDown() {
            // The description is shown with DisplayEntry, which leaves the panel up until something
            // clears it. Nothing did, so walking out of LaMut left the tavern's description painted
            // across the travel HUD for the rest of the session (2026-09-09). LocationScenePlayer
            // .Hide() calls this before deactivating the screen.
            var dialogs = new ClearCountingDialogs();
            _screen.Construct(dialogs, null, _session, null, null, null, null, null, null, null);

            _screen.ClearDescription();

            Assert.That(dialogs.Cleared, Is.EqualTo(1));
        }

        /// <summary>Counts <c>ClearDialog</c>; every other member is unreachable from this test.</summary>
        internal class ClearCountingDialogs : BakAgain.UI.IDialogManager {
            public int Cleared { get; private set; }
            public int ClickThrough { get; private set; }
            public virtual void ClearDialog() => Cleared++;
            public void LetClicksThroughPanel() => ClickThrough++;
            public Cysharp.Threading.Tasks.UniTask ShowEntry(GameData.Resources.Dialog.DialogEntry entry,
                System.Action<UnityEngine.UIElements.VisualElement, GameData.Resources.Layout.LayoutHint> decorate,
                System.Threading.CancellationToken cancellationToken = default) => Cysharp.Threading.Tasks.UniTask.CompletedTask;
            public UniTask<UnityEngine.Color[]> ResolvePaletteAsync() => UniTask.FromResult<UnityEngine.Color[]>(null);

            public UniTask ShowEntry(GameData.Resources.Dialog.DialogEntry entry,
                System.Threading.CancellationToken cancellationToken = default) => UniTask.CompletedTask;
            public UniTask ShowEntry(GameData.Resources.Dialog.DialogPlay play,
                System.Threading.CancellationToken cancellationToken = default) => UniTask.CompletedTask;
            public UniTask DisplayEntry(GameData.Resources.Dialog.DialogEntry entry,
                System.Threading.CancellationToken cancellationToken = default) => UniTask.CompletedTask;
            public UniTask DisplayEntry(GameData.Resources.Dialog.DialogPlay play,
                System.Threading.CancellationToken cancellationToken = default) => UniTask.CompletedTask;
            public UniTask<UnityEngine.UIElements.VisualElement> BuildStyledBoxAsync(
                GameData.Resources.Dialog.DialogEntry entry, UnityEngine.UIElements.VisualElement host)
                => UniTask.FromResult<UnityEngine.UIElements.VisualElement>(null);
            public virtual UniTask<GameData.Resources.Dialog.DialogPlay> ResolveById(int id,
                System.Threading.CancellationToken cancellationToken = default)
                => UniTask.FromResult<GameData.Resources.Dialog.DialogPlay>(null);
            public void SetActivePalette(Color[] palette) { }
            public System.Func<(string Image, string Palette)?> SceneSpeakerBackdrop { get; set; }
            public virtual UniTask<int> ShowById(int id,
                System.Threading.CancellationToken cancellationToken = default) => UniTask.FromResult(-1);
            public UniTask<bool> ShowAcceptOrCancelById(int id, System.Threading.CancellationToken ct = default) =>
                UniTask.FromResult(false);
            public UniTask<bool> ShowConfirmById(int id,
                System.Threading.CancellationToken cancellationToken = default) => UniTask.FromResult(false);
            // "Nothing resolved" -- not -1, which the temple's service menu loops on (TASK-1111).
            public UniTask<int> ShowChoiceIndexById(int id,
                System.Threading.CancellationToken cancellationToken = default) =>
                UniTask.FromResult(GameData.Resources.Scene.GdsActionDispatch.NothingResolved);
        }

        /// <summary>
        /// TASK-1152 row 1: the shopkeeper's last page is still drawn when the inventory screen fades
        /// the town out (inventoryScreen_run @0x546f3), so a shop or a container keeps it, like the inn; an
        /// ordinary staying action still takes it down first.
        /// </summary>
        [Test]
        public void AShopOrAContainerKeepsTheLastPageForItsFade() {
            Assert.IsFalse(LocationScreen.ClearsThePageFirst(GdsActionDispatch.ActionKind.ShopScreen));
            Assert.IsFalse(LocationScreen.ClearsThePageFirst(GdsActionDispatch.ActionKind.Container));
            Assert.IsFalse(LocationScreen.ClearsThePageFirst(GdsActionDispatch.ActionKind.Inn));
            Assert.IsTrue(LocationScreen.ClearsThePageFirst(GdsActionDispatch.ActionKind.Teleport), "control");
        }

        /// <summary>
        /// TASK-1152 row 2: the shop's own ramps, not the world's. In, the inventory screen fades the
        /// town out and itself in at step 8 (inventoryScreen_run @0x546f3); back, the town fades it out at step 8
        /// and itself in at step 4, 17 writes (GDS_RunScene @0x4de9d).
        /// </summary>
        [Test]
        public void TheShopFadesUseTheOriginalsRamps() {
            var inner = new RecordingFade();
            var fade = new LocationScreen.InventoryScreenFade(inner);

            fade.FadeOutAsync().Forget();
            fade.FadeInAsync().Forget();
            fade.FadeOutAsync().Forget();
            fade.FadeInAsync().Forget();

            float step8 = BakAgain.UI.Navigation.ScreenFade.InventoryFadeInSeconds;
            Assert.That(inner.Calls, Is.EqualTo(new[] {
                $"out {step8}", $"in {step8}", $"out {step8}",
                $"in {BakAgain.UI.Navigation.ScreenFade.LocationDurationSeconds}",
            }));
        }

        private sealed class RecordingFade : BakAgain.UI.Navigation.IScreenFade {
            public readonly System.Collections.Generic.List<string> Calls = new();
            public UniTask FadeOutAsync() { Calls.Add("out default"); return UniTask.CompletedTask; }
            public UniTask FadeInAsync() { Calls.Add("in default"); return UniTask.CompletedTask; }
            public UniTask FadeOutAsync(float seconds) { Calls.Add($"out {seconds}"); return UniTask.CompletedTask; }
            public UniTask FadeInAsync(float seconds) { Calls.Add($"in {seconds}"); return UniTask.CompletedTask; }
        }

        [Test]
        public void ALocationBeingLeftTakesNoMoreClicks() {
            // Issue #6: Exit, then Buy/Sell during the leave fade, opened the shop over a location
            // already torn down. Action 1 (leave) asks for a transition; a second click must not act.
            int transitions = 0;
            _screen.Bind(new GdsScene("GDSTEST.DAT"), 1, 1, _ => transitions++);

            _screen.PrimaryAction(GdsActionDispatch.LeaveSceneActionId);
            _screen.PrimaryAction(GdsActionDispatch.LeaveSceneActionId);
            Assert.That(transitions, Is.EqualTo(1));

            // The next scene's Bind takes clicks again.
            _screen.Bind(new GdsScene("GDSTEST.DAT"), 1, 2, _ => transitions++);
            _screen.PrimaryAction(GdsActionDispatch.LeaveSceneActionId);
            Assert.That(transitions, Is.EqualTo(2));
        }

        [Test]
        public void OneActionAtATime() {
            // A second click before the first action's dialog was up started a second action, and its
            // dialog left the first one's wait unanswerable. The original's scene loop runs one.
            var dialogs = new NeverAnsweringDialogs();
            _screen.Construct(dialogs, null, _session, null, null, null, null, null, null, null);
            var scene = new GdsScene("GDSTEST.DAT") {
                Hotspots = new[] { new GdsHotspot { ActionDialogId = 4242, ActionCode = DialogOnlyCode } },
            };
            _screen.Bind(scene, 1, 1, _ => { });
            int buySell = GdsSceneRules.ActionIdFor(0);

            _screen.PrimaryAction(buySell);
            _screen.PrimaryAction(buySell);
            Assert.That(dialogs.Shown, Is.EqualTo(1));

            // A new scene is not held back by an action left running in the old one.
            _screen.Bind(scene, 1, 2, _ => { });
            _screen.PrimaryAction(buySell);
            Assert.That(dialogs.Shown, Is.EqualTo(2));
        }

        [Test]
        public void AnExamineIsAnActionToo() {
            // Right-click, then left-click before the description had loaded: both dialogs went up, one
            // replaced the other, and its wait never ended.
            var dialogs = new NeverAnsweringDialogs();
            _screen.Construct(dialogs, null, _session, null, null, null, null, null, null, null);
            _screen.Bind(new GdsScene("GDSTEST.DAT") {
                Hotspots = new[] { new GdsHotspot { ActionDialogId = 4242, ExamineDialogId = 4243, ActionCode = DialogOnlyCode } },
            }, 1, 1, _ => { });
            int buySell = GdsSceneRules.ActionIdFor(0);

            _ = _screen.SecondaryAction(buySell);
            Assert.That(dialogs.Resolving, Is.EqualTo(1), "the control: the description is loading");
            _screen.PrimaryAction(buySell);
            Assert.That(dialogs.Shown, Is.EqualTo(0));
        }

        private sealed class NeverAnsweringDialogs : ClearCountingDialogs {
            public int Shown { get; private set; }
            public int Resolving { get; private set; }
            public override UniTask<GameData.Resources.Dialog.DialogPlay> ResolveById(int id, System.Threading.CancellationToken cancellationToken = default) {
                Resolving++;
                return new UniTaskCompletionSource<GameData.Resources.Dialog.DialogPlay>().Task;
            }
            public override UniTask<int> ShowById(int id, System.Threading.CancellationToken cancellationToken = default) {
                Shown++;
                return new UniTaskCompletionSource<int>().Task;
            }
        }

        [Test]
        public void TheChapterEndHotspotRaisesTheWorldLoopExitRequest() {
            Assert.That(_session.ChapterTransitionPending, Is.EqualTo(0), "precondition");

            Dispatch(EndChapterCode);

            Assert.That(_session.ChapterTransitionPending,
                Is.EqualTo(GameData.Resources.GameState.ChapterTransition.AdvanceRequest));
        }

        [Test]
        public void AnOrdinaryExitDoesNotEndTheChapter() {
            // The arm next door: code 2 is dialog-only and leaves the request alone. Without this,
            // a fix that set the request unconditionally would look correct.
            Dispatch(DialogOnlyCode);

            Assert.That(_session.ChapterTransitionPending, Is.EqualTo(0));
        }

        /// <summary>Code 15 — the only action code that ends a chapter.</summary>
        private const int EndChapterCode = 15;

        /// <summary>Code 2 — shows its dialog and stays put.</summary>
        private const int DialogOnlyCode = 2;

        /// <summary>
        /// Runs one action code through the screen's own dispatch.
        /// </summary>
        /// <remarks>
        /// The EndChapter arm has no await before it writes, so the returned task has already run
        /// past the assignment by the time Invoke returns.
        /// </remarks>
        private void Dispatch(int actionCode) {
            MethodInfo dispatch = typeof(LocationScreen).GetMethod(
                "Dispatch", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(dispatch, Is.Not.Null, "LocationScreen.Dispatch was renamed");

            var hotspot = new GdsHotspot { ActionCode = actionCode };
            _ = (UniTask)dispatch.Invoke(_screen, new object[] { hotspot, 0, actionCode });
        }
    }
}
