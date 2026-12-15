namespace BakAgain.Tests.PlayMode.UI.Spells {
    using System.Reflection;
    using BakAgain.UI.InputCore;
    using BakAgain.UI.Spells;
    using Cysharp.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine;

    /// <summary>
    /// While a power is being chosen the original reads only the ring, the click and Escape
    /// (UI_SelectSpellCost, @0x69718; menu_pollInput is not called), so a click on Exit and
    /// the M key do nothing there. Escape still closes. The port closed on all three (TASK-1128 row 5).
    /// </summary>
    public class CastPowerChoiceExitTests {
        private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Instance;
        private GameObject _go;
        private BakAgain.Tests.EnhancedPrefsStash _stash;

        private sealed class CountingNavigator : BakAgain.UI.Navigation.IScreenNavigator {
            public int Pops;
            public BakAgain.UI.Navigation.IScreen Current => null;
            public UniTask ResetTo(BakAgain.UI.Navigation.IScreen root) => UniTask.CompletedTask;
            public UniTask Push(BakAgain.UI.Navigation.IScreen screen) => UniTask.CompletedTask;
            public UniTask PushAndWaitAsync(BakAgain.UI.Navigation.IScreen screen) => UniTask.CompletedTask;
            public UniTask Pop() { Pops++; return UniTask.CompletedTask; }
            public UniTask Replace(BakAgain.UI.Navigation.IScreen screen) => UniTask.CompletedTask;
            public UniTask Clear() => UniTask.CompletedTask;
        }

        [SetUp]
        public void SetUp() => _stash = BakAgain.Tests.EnhancedPrefsStash.Take();

        [TearDown]
        public void TearDown() {
            if (_go != null) Object.DestroyImmediate(_go);
            _stash.Restore();
        }

        private CastScreen ChoosingAPower(FakePointer pointer, CountingNavigator nav) {
            _go = new GameObject("CastScreenUnderTest");
            _go.SetActive(false);
            var screen = _go.AddComponent<CastScreen>();
            screen.Construct(null, pointer, nav, null, new BakAgain.Core.GameSession(), null);
            typeof(CastScreen).GetField("_sliderSpell", Any).SetValue(screen, 3);
            return screen;
        }

        [Test]
        public void AClickOnExitDuringThePowerChoiceDoesNothing() {
            var pointer = new FakePointer();
            var nav = new CountingNavigator();
            CastScreen screen = ChoosingAPower(pointer, nav);
            pointer.Primary.SetDown(false, releasedThisFrame: true);   // the click that hit Exit

            screen.PrimaryAction(1);

            Assert.AreEqual(0, nav.Pops, "the spellbook stays");
            Assert.AreEqual(3, (int)typeof(CastScreen).GetField("_sliderSpell", Any).GetValue(screen), "and the choice goes on");
        }

        [Test]
        public void MDuringThePowerChoiceDoesNothing() {
            var nav = new CountingNavigator();
            CastScreen screen = ChoosingAPower(new FakePointer(), nav);
            Assert.IsTrue(screen.OnUnmatchedScancode(0x32), "M is still this screen's key");
            Assert.AreEqual(0, nav.Pops, "but it does not close the spellbook mid-choice");
        }

        [Test]
        public void EscapeDuringThePowerChoiceStillCloses() {
            var nav = new CountingNavigator();
            CastScreen screen = ChoosingAPower(new FakePointer(), nav);   // no button: a key
            screen.PrimaryAction(1);
            Assert.AreEqual(1, nav.Pops);
        }
    
        /// <summary>
        /// The opening wipe and a school switch block in the original (Spell_ShowWindowWithWipe,
        /// The original's gfx_WipeStripesFromCenter_ovr173 @0x69925 and UI_Cast_Spell @0x69a97; the hold, load, cue and morph at 2332-2348), so a click made while
        /// either runs is not read. The port's were asynchronous and Exit closed the screen mid-wipe
        /// (TASK-1128 rows 7 and 9).
        /// </summary>
        [Test]
        public void ExitIsNotReadWhileTheScreenSettles() {
            var nav = new CountingNavigator();
            _go = new GameObject("CastScreenUnderTest");
            _go.SetActive(false);
            var screen = _go.AddComponent<CastScreen>();
            screen.Construct(null, new FakePointer(), nav, null, new BakAgain.Core.GameSession(), null);
            FieldInfo settling = typeof(CastScreen).GetField("_settling", Any);
            Assert.IsNotNull(settling, "the screen counts what is still settling");

            settling.SetValue(screen, 1);
            screen.PrimaryAction(1);
            Assert.AreEqual(0, nav.Pops, "mid-wipe or mid-morph: not read");

            settling.SetValue(screen, 0);
            screen.PrimaryAction(1);
            Assert.AreEqual(1, nav.Pops, "settled: Exit closes");
        }
    
        /// <summary>
        /// A right-click (or keypad +) picks a symbol or a power too: getMouseClick passes either
        /// button (getMouseClick @0x5f59a), read at the original's UI_SelectSpellCost @0x69718 and 2311 (TASK-1128 row 6).
        /// </summary>
        [Test]
        public void TheRightButtonPicksAsTheLeftDoes() {
            var pointer = new FakePointer();
            Assert.IsFalse(CastScreen.Picks(pointer), "control: no button, no pick");
            pointer.Secondary.SetDown(true, pressedThisFrame: true);
            Assert.IsTrue(CastScreen.Picks(pointer), "the right button picks");
        }
    }
}
