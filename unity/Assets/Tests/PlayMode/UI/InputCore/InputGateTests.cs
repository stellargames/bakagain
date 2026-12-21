namespace BakAgain.Tests.PlayMode.UI.InputCore {
    using BakAgain.UI.InputCore;
    using NUnit.Framework;
    using UnityEngine;

    /// <summary>
    /// No input while the screen is changing (issue #6: Exit, then Buy/Sell during the leave fade,
    /// opened the shop over a location already torn down).
    /// </summary>
    public class InputGateTests {
        private GameObject _owner;
        private bool _covering;

        private sealed class CountingLayer : IInputLayer {
            public int Seen { get; private set; }
            public string Id => "counter";
            public CaptureMode CaptureMode => CaptureMode.Exclusive;
            public bool WantsFocus => true;
            public bool HandleIntent(UiIntent intent) { Seen++; return true; }
            public void OnPushed() { }
            public void OnPopped() { }
            public void OnActiveChanged(bool isActive) { }
        }

        [SetUp]
        public void SetUp() {
            InputGate.Reset();
            _owner = new GameObject("InputGateSource");
            _covering = false;
            InputGate.AddSource(_owner, () => _covering);
        }

        [TearDown]
        public void TearDown() {
            if (_owner != null) { Object.DestroyImmediate(_owner); }
            InputGate.Reset();
        }

        [Test]
        public void AnIntentDuringACoverReachesNoLayer() {
            var stack = new InputLayerStack();
            var layer = new CountingLayer();
            stack.Push(layer);

            _covering = true;
            Assert.IsFalse(stack.DispatchIntent(UiIntent.Activate()));
            Assert.AreEqual(0, layer.Seen);

            _covering = false;
            Assert.IsTrue(stack.DispatchIntent(UiIntent.Activate()), "control: uncovered, it is delivered");
            Assert.AreEqual(1, layer.Seen);
        }

        [Test]
        public void ADestroyedSourceStopsBlocking() {
            // A cover torn down mid-fade (Play Mode ending, a test) must not hold the gate shut.
            _covering = true;
            Assert.IsTrue(InputGate.IsBlocked);

            Object.DestroyImmediate(_owner);

            Assert.IsFalse(InputGate.IsBlocked);
        }

        [Test]
        public void AButtonHeldAcrossTheCoverIsSwallowedUntilLetGo() {
            // Its press was on the screen being left: the release must not act on the next one.
            _covering = true;
            InputGate.Tick(anyPointerHeld: true);
            _covering = false;

            InputGate.Tick(anyPointerHeld: true);
            Assert.IsTrue(InputGate.PointerBlocked, "still held: swallowed");
            Assert.IsFalse(InputGate.IsBlocked, "keys are not held back by it");

            InputGate.Tick(anyPointerHeld: false);
            Assert.IsFalse(InputGate.PointerBlocked, "let go: the pointer is back");
        }

        [Test]
        public void NoCoverSwallowsNothing() {
            InputGate.Tick(anyPointerHeld: true);
            Assert.IsFalse(InputGate.PointerBlocked);
        }
    }
}
