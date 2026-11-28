namespace BakAgain.Tests.Editor.UI.InputCore {
    using System.Collections.Generic;
    using BakAgain.UI.InputCore;
    using NUnit.Framework;

    /// <summary>
    /// TASK-1151: during a blocking animation the original reads no input, but the BIOS keyboard
    /// buffer keeps the keys and the screen's loop reads them once the animation is over.
    /// </summary>
    public class HeldKeysTests {
        [Test]
        public void AKeyPressedWhileHeldActsOnceReleased() {
            int cancels = 0;
            bool held = true;
            var layer = new NavigableLayer("inventory", CaptureMode.Exclusive, new List<NavWidget>(),
                () => cancels++, null) { HoldsKeys = () => held };

            Assert.IsTrue(layer.HandleIntent(UiIntent.Cancel()), "the key is taken, not passed on");
            Assert.AreEqual(0, cancels, "nothing happens during the animation");

            held = false;
            layer.ReleaseHeldKeys();
            Assert.AreEqual(1, cancels, "and it acts when the animation is over");

            layer.ReleaseHeldKeys();
            Assert.AreEqual(1, cancels, "once");
        }

        // Enter with nothing focused reaches the screen as its scancode, which makes it countable.
        private static NavigableLayer Layer(System.Func<bool> held, System.Action onEnter, System.Action onCancel = null) =>
            new NavigableLayer("inventory", CaptureMode.Exclusive, new List<NavWidget>(),
                onCancel ?? (() => { }), null,
                onUnmatchedScancode: _ => { onEnter(); return true; }) { HoldsKeys = held };

        [Test]
        public void TheBufferHoldsFifteenKeys() {
            int enters = 0;
            bool held = true;
            NavigableLayer layer = Layer(() => held, () => enters++);
            for (int i = 0; i < 20; i++) {
                layer.HandleIntent(UiIntent.Activate());
            }

            held = false;
            layer.ReleaseHeldKeys();

            Assert.AreEqual(NavigableLayer.HeldKeyCapacity, enters);
        }

        [Test]
        public void AReplayedKeyThatStartsAnotherAnimationLeavesTheRestWaiting() {
            int enters = 0;
            bool held = true;
            NavigableLayer layer = Layer(() => held, () => { enters++; held = true; });
            layer.HandleIntent(UiIntent.Activate());
            layer.HandleIntent(UiIntent.Activate());

            held = false;
            layer.ReleaseHeldKeys();
            Assert.AreEqual(1, enters);

            held = false;
            layer.ReleaseHeldKeys();
            Assert.AreEqual(2, enters);
        }

        /// <summary>
        /// A replayed Cancel closes the screen, so the keys behind it are dropped: replayed into the
        /// closing screen, a second Escape would cancel again and could close the screen under it
        /// (release review 2026-11-28).
        /// </summary>
        [Test]
        public void AReplayedCancelDropsTheKeysBehindIt() {
            int cancels = 0, enters = 0;
            bool held = true;
            NavigableLayer layer = Layer(() => held, () => enters++, () => cancels++);
            layer.HandleIntent(UiIntent.Cancel());
            layer.HandleIntent(UiIntent.Cancel());
            layer.HandleIntent(UiIntent.Activate());

            held = false;
            layer.ReleaseHeldKeys();
            layer.ReleaseHeldKeys();

            Assert.AreEqual(1, cancels, "one Escape closes the screen");
            Assert.AreEqual(0, enters, "nothing after it reaches the closing screen");
        }
    }
}
