namespace BakAgain.Tests.Editor.UI.InputCore {
    using BakAgain.UI.InputCore;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.InputSystem;

    /// <summary>
    /// A finger is the primary button even when the device also reports a mouse (TASK-789). On the
    /// owner's phone the cast screen saw hover but no press: the button read only the mouse.
    /// </summary>
    public class SystemInputSourceTouchTests : InputTestFixture {
        [Test]
        public void ATouchPressesThePrimaryButton_WithAMousePresentToo() {
            InputSystem.AddDevice<Mouse>();
            InputSystem.AddDevice<Touchscreen>();
            var source = new SystemInputSource();
            try {
                IPointerButton primary = ((IPointer)source).Primary;

                BeginTouch(1, new Vector2(100, 100));

                Assert.IsTrue(primary.PressedThisFrame, "the touch was not seen as a press");
                Assert.IsTrue(primary.IsDown);

                EndTouch(1, new Vector2(100, 100));

                Assert.IsTrue(primary.ReleasedThisFrame);
                Assert.IsFalse(primary.IsDown);
            } finally {
                source.Dispose();
            }
        }

        // Read through Enhanced Touch: every finger down, none that has lifted.
        [Test]
        public void FingersAreTheTouchesDown() {
            InputSystem.AddDevice<Touchscreen>();
            var source = new SystemInputSource();
            try {
                BeginTouch(1, new Vector2(100, 100));
                BeginTouch(2, new Vector2(300, 200));
                Assert.AreEqual(2, ((IPointer)source).Fingers.Count);

                EndTouch(1, new Vector2(100, 100));
                InputSystem.Update();
                var fingers = ((IPointer)source).Fingers;
                Assert.AreEqual(1, fingers.Count);
                Assert.AreEqual(new Vector2(300, 200), fingers[0].Position);
            } finally {
                source.Dispose();
            }
        }

        [Test]
        public void TheMouseButtonStillPresses() {
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            InputSystem.AddDevice<Touchscreen>();
            var source = new SystemInputSource();
            try {
                Press(mouse.leftButton);
                Assert.IsTrue(((IPointer)source).Primary.PressedThisFrame);
            } finally {
                source.Dispose();
            }
        }
    }
}
