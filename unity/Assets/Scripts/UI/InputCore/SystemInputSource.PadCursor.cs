namespace BakAgain.UI.InputCore {
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;

    /// <summary>
    /// The pad cursor (TASK-863, spec docs/specs/2026-10-15-gamepad-menus-design.md): a Mouse device added at
    /// runtime, moved by a stick, A its left button and X its right. Being a real device, both the IPointer
    /// pollers (arena, cast ring, locations, full map) and UI Toolkit's clicks and drags see it.
    /// </summary>
    public sealed partial class SystemInputSource {
        // Full deflection crosses the screen's height in this many seconds; the response is squared, for aim.
        private const float PadCursorSecondsPerHeight = 0.9f;

        private Mouse _padMouse;
        private Vector2 _padPosition;
        private bool _padLeft, _padRight;

        internal bool PadCursorOn => _padMouse != null;

        /// <summary>A real mouse moved or clicked this frame: the player has taken it back.</summary>
        internal bool RealMouseActed {
            get {
                Mouse real = UnityEngine.InputSystem.Mouse.current;
                return real != null && real != _padMouse && (real.delta.ReadValue() != Vector2.zero
                    || real.leftButton.wasPressedThisFrame || real.rightButton.wasPressedThisFrame);
            }
        }

        /// <summary>Shows, moves or removes the pad cursor; once a frame, from the adapter.</summary>
        internal void TickPadCursor(Gamepad pad, bool on, bool rightStick) {
            if (!on || pad == null) {
                RemovePadCursor();
                return;
            }
            bool fresh = _padMouse == null;
            if (fresh) {
                // Where the pointer already is, so turning it on does not jump.
                Vector2 at = UnityEngine.InputSystem.Pointer.current is Mouse m ? m.position.ReadValue() : Vector2.zero;
                _padPosition = at != Vector2.zero ? at : new Vector2(Screen.width / 2f, Screen.height / 2f);
                _padMouse = InputSystem.AddDevice<Mouse>("PadCursor");
            }
            Vector2 stick = (rightStick ? pad.rightStick : pad.leftStick).ReadValue();
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            Vector2 delta = stick * stick.magnitude * (Screen.height / PadCursorSecondsPerHeight) * dt;
            // Its buttons are the pad's Choose and Inspect, wherever the Controls page moved them.
            bool left = ClicksWithPad(pad), right = PadButton(PadInspect)?.isPressed ?? false;
            // Only on a change: an idle pad must not take "current" back from a real mouse.
            if (!fresh && delta == Vector2.zero && left == _padLeft && right == _padRight) {
                return;
            }
            _padPosition = new Vector2(Mathf.Clamp(_padPosition.x + delta.x, 0, Screen.width - 1),
                Mathf.Clamp(_padPosition.y + delta.y, 0, Screen.height - 1));
            _padLeft = left;
            _padRight = right;
            InputSystem.QueueStateEvent(_padMouse, new MouseState { position = _padPosition, delta = delta }
                .WithButton(MouseButton.Left, left).WithButton(MouseButton.Right, right));
        }

        // Any of them: a keyboard row bound to a pad button (possible until 0.11.2) is a second Choose.
        private bool ClicksWithPad(Gamepad pad) {
            foreach (InputControl control in Activate.controls) {
                if (control.device == pad && control is UnityEngine.InputSystem.Controls.ButtonControl { isPressed: true }) {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Whether the pad cursor clicks with this button: it means nothing else while the cursor is on.</summary>
        internal bool PadCursorClicksWith(InputControl button) =>
            PadCursorOn && (button == PadButton(PadInspect) || Binds(Activate, button));

        private void RemovePadCursor() {
            if (_padMouse == null) {
                return;
            }
            if (_padMouse.added) {
                InputSystem.RemoveDevice(_padMouse);
            }
            _padMouse = null;
            _padLeft = _padRight = false;
        }
    }
}
