namespace BakAgain.Tests.PlayMode.UI.Inventory {
    using BakAgain.Core;
    using BakAgain.UI.Inventory;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Data;
    using GameData.Resources.Inventory;
    using NUnit.Framework;
    using System.Collections;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;

    /// <summary>
    /// When the picklock screen's answer becomes available.
    /// </summary>
    /// <remarks>
    /// <b><c>IScreenNavigator.Push</c> returns once the screen is SHOWN, not once it closes.</b>
    /// Three world handlers read <c>LockOpened</c> on the line after awaiting the push — a frame or
    /// two after the screen appeared and long before the player had touched the lock — so it was
    /// always false. A chest the party picked open stayed locked, a door stayed shut, a crossing
    /// stayed barred; the screen looked right and said the right thing, and nothing downstream of
    /// it ever ran.
    ///
    /// <para>These pin the timing rather than the outcome: the answer must not be available while
    /// the screen is still up, and leaving by Exit must answer rather than hang the caller.</para>
    /// </remarks>
    [TestFixture]
    public class LockOutcomeTests {
        private GameObject _go;
        private PanelSettings _panelSettings;
        private GameSession _session;
        private InventoryMenu _menu;

        [SetUp]
        public void SetUp() {
            _go = new GameObject("LockOutcomeUnderTest");
            var document = _go.AddComponent<UIDocument>();
            _panelSettings = BakAgain.Tests.TestSupport.TestPanelSettings.Create();
            document.panelSettings = _panelSettings;

            _menu = _go.AddComponent<InventoryMenu>();
            _session = new GameSession();
            _menu.Construct(_session, new NoOpResources(), new NoOpNavigator(),
                new BakAgain.Core.Services.DialogExecutor(
                    new Microsoft.Extensions.Logging.Abstractions.NullLogger<
                        BakAgain.Core.Services.DialogExecutor>(),
                    _session, new BakAgain.Core.Services.GameClock(_session)),
                new NoOpDialogs());
        }

        [TearDown]
        public void TearDown() {
            if (_go != null) { Object.DestroyImmediate(_go); }
            if (_panelSettings != null) { Object.DestroyImmediate(_panelSettings); }
        }

        [UnityTest]
        public IEnumerator TheAnswerIsNotAvailableWhileTheScreenIsStillUp() {
            GivenSomethingToTryWith();
            Assert.That(_menu.SetLock(20), Is.True);

            UniTask<bool> outcome = _menu.LockOutcomeAsync();
            yield return null;
            yield return null;

            // The whole defect in one assertion: this used to be answerable immediately, which is
            // what let a caller read "not opened" a frame after the lock appeared on screen.
            Assert.That(outcome.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [UnityTest]
        public IEnumerator LeavingTheLockAloneAnswersFalseRatherThanHangingTheCaller() {
            GivenSomethingToTryWith();
            _menu.SetLock(20);
            UniTask<bool> outcome = _menu.LockOutcomeAsync();

            yield return ScreenLeave.LeaveAsync(_menu).ToCoroutine();

            Assert.That(outcome.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(outcome.GetAwaiter().GetResult(), Is.False);
        }

        [Test]
        public void AScreenThatWasNeverShowingALockAnswersFalse() {
            // The handlers call this unconditionally after a push; with no lock in play it must
            // return an already-completed false rather than a null task.
            UniTask<bool> outcome = _menu.LockOutcomeAsync();

            Assert.That(outcome.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(outcome.GetAwaiter().GetResult(), Is.False);
        }

        [Test]
        public void APickCarriedByAMemberBeyondCharacterTwoCounts() {
            // Chapter 3's party is James, Owyn, Gorath (characters 4,2,1). Packs are keyed by
            // character, so walking roster POSITIONS 0..2 read Locklear's pack and missed James's.
            var pack = new RuntimeContainer { Capacity = 4, ContainerType = SaveGameContainerType.Inventory };
            pack.Items.Add(new RuntimeItem(
                (byte)GameData.Resources.Character.LockPicking.LockpickObjectId, 5, 0));
            _session.SetActorInventoryForTest(4, pack);
            _session.SetActiveParty(3, new byte[] { 4, 2, 1 });

            Assert.That(_menu.SetLock(20), Is.True);
        }

        [Test]
        public void DroppingADraggedItemLeavesTheLockPicturesLoaded() {
            // The lock pieces are loaded with the screen as owner. Dropping a dragged item used to
            // release everything the screen owned, so an HD Art lock went white until the verdict
            // redrew it (TASK-1308).
            var resources = new ReleaseRecorder();
            _menu.Construct(_session, resources, new NoOpNavigator(),
                new BakAgain.Core.Services.DialogExecutor(
                    new Microsoft.Extensions.Logging.Abstractions.NullLogger<
                        BakAgain.Core.Services.DialogExecutor>(),
                    _session, new BakAgain.Core.Services.GameClock(_session)),
                new NoOpDialogs());
            const System.Reflection.BindingFlags Any =
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            typeof(InventoryMenu).GetField("_ghost", Any).SetValue(_menu, new VisualElement());

            typeof(InventoryMenu).GetMethod("DestroyGhost", Any).Invoke(_menu, null);

            Assert.That(resources.Released, Is.Not.Empty, "the ghost's own handle is released");
            Assert.That(resources.Released, Has.None.SameAs(_menu));
        }

        private sealed class ReleaseRecorder : BakAgain.ResourceManagement.IResourceProviderService {
            public readonly System.Collections.Generic.List<object> Released =
                new System.Collections.Generic.List<object>();

            public UniTask<T> LoadAssetAsync<T>(object key, object owner) where T : class =>
                UniTask.FromResult<T>(null);

            public void ReleaseAssets(object owner) => Released.Add(owner);
        }

        /// <summary>SetLock refuses outright when the working set comes out empty.</summary>
        private void GivenSomethingToTryWith() {
            var pack = new RuntimeContainer {
                Capacity = 4,
                ContainerType = SaveGameContainerType.Inventory,
            };
            pack.Items.Add(new RuntimeItem(
                (byte)GameData.Resources.Character.LockPicking.LockpickObjectId, 5, 0));
            _session.SetActorInventoryForTest(0, pack);
            // The picks are counted over the ACTIVE party's packs, as in play; a pack nobody in
            // the party carries is not "something to try with".
            _session.SetActiveParty(1, new byte[] { 0 });
        }
    }
}
