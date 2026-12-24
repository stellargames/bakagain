namespace BakAgain.UI.InputCore {
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    
    /// <summary>The ONE class that reads Unity Input System devices for positional/analog input.
    /// Implements IPointer (thin proxy over Pointer.current) and IGameplayInput (Task 5). Everything
    /// else injects the interfaces. Kept on the input-leak-gate allowlist.</summary>
    public sealed partial class SystemInputSource : IPointer, System.IDisposable {
        /// <summary>
        /// One pointer button, read from any of several controls — <b>the keypad substitutes for
        /// the mouse.</b>
        /// </summary>
        /// <remarks>
        /// <c>getMouseOrKeyBoardClick</c> (@0x2ac56) polls keypad 5 and keypad 0 in
        /// the same expression as the left mouse button, and keypad + as the right, rather than
        /// translating them somewhere earlier. So a keyboard-only player has BOTH buttons, and
        /// reading only real mouse buttons quietly removes that — see
        /// <c>MenuClickButton.PrimaryScanCodes</c>.
        ///
        /// <para><b>Release needs all of them up, not any one of them.</b> Holding keypad 5 and
        /// releasing the mouse is not a release: the original polls a combined expression each
        /// frame, so the button is down while ANY of its controls is. Reporting the release on the
        /// first control to come up would end a drag the player is still making.</para>
        /// </remarks>
        private sealed class DeviceButton : IPointerButton {
            private readonly System.Func<ButtonControl>[] _get;
            // The mouse button and the keypad's stand-ins, both remappable (TASK-1080); an action is pressed
            // while any of its controls is.
            private readonly InputAction[] _keys;
            public DeviceButton(InputAction[] keys, params System.Func<ButtonControl>[] get) { _keys = keys; _get = get; }

            private bool AnyAction(System.Func<InputAction, bool> test) {
                foreach (InputAction a in _keys) {
                    if (test(a)) { return true; }
                }
                return false;
            }

            public bool IsDown => !InputGate.PointerBlocked && RawIsDown;
            public bool PressedThisFrame => !InputGate.PointerBlocked && RawPressedThisFrame;
            public bool ReleasedThisFrame => !InputGate.PointerBlocked && RawReleasedThisFrame;

            internal bool RawBusy => RawIsDown || RawReleasedThisFrame;

            private bool RawIsDown {
                get {
                    if (AnyAction(a => a.IsPressed())) { return true; }
                    foreach (System.Func<ButtonControl> g in _get) {
                        if (g()?.isPressed ?? false) { return true; }
                    }
                    return false;
                }
            }

            private bool RawPressedThisFrame {
                get {
                    if (AnyAction(a => a.WasPressedThisFrame())) { return true; }
                    foreach (System.Func<ButtonControl> g in _get) {
                        if (g()?.wasPressedThisFrame ?? false) { return true; }
                    }
                    return false;
                }
            }

            private bool RawReleasedThisFrame {
                get {
                    if (AnyAction(a => a.IsPressed())) { return false; }
                    bool any = AnyAction(a => a.WasReleasedThisFrame());
                    foreach (System.Func<ButtonControl> g in _get) {
                        ButtonControl c = g();
                        if (c == null) { continue; }
                        if (c.isPressed) { return false; }   // still held on another control
                        any |= c.wasReleasedThisFrame;
                    }
                    return any;
                }
            }
        }

        // The pad cursor, while it is on, is the pointer: a real mouse that moves turns it off (the adapter).
        private Mouse Mouse => _padMouse ?? UnityEngine.InputSystem.Mouse.current;
        private Pointer Pointer => _padMouse ?? UnityEngine.InputSystem.Pointer.current;

        private readonly DeviceButton _primary;
        private readonly DeviceButton _secondary;

        public SystemInputSource() {
            // Every device that can press, not "the mouse, else the pointer": Android can report a
            // Mouse alongside the touchscreen, and then a finger was never read as a press — the
            // cast screen saw hover but no click (TASK-789). DeviceButton ORs its controls.
            InitKeys();
            UnityEngine.InputSystem.EnhancedTouch.EnhancedTouchSupport.Enable();   // counted: Dispose disables it
            // A mouse's own press is its left button, so it is read through the (movable) click, never here.
            _primary = new DeviceButton(new[] { _selectButton, _selectKeys },
                () => Touchscreen.current?.press,
                () => Pointer is Mouse ? null : Pointer?.press);
            _secondary = new DeviceButton(new[] { _inspectButton, _inspectKeys },
                () => PadXIsSecondary ? PadButton(PadInspect) : null);
            InitGameplay(); // Task 5
            BuildSlots();
#if UNITY_EDITOR
            InitModelDebug(); // Task 7 — editor-only debug harness reads
#endif
        }

        /// <summary>
        /// Disables and releases every action this class created.
        /// </summary>
        /// <remarks>
        /// <b>An enabled InputAction keeps a state-change monitor registered on its controls, and
        /// that outlives the object.</b> Without this, each container build left thirteen enabled
        /// actions behind whose owner was gone; the Input System kept notifying them until the
        /// notification hit a dead InputActionState and threw from inside the monitor, once per
        /// input event, for the rest of the session.
        ///
        /// <para>VContainer calls this because the container CREATES this singleton — see
        /// <c>InputCoreInstaller</c>, where the same distinction bit the shared action asset.</para>
        /// </remarks>
        public void Dispose() {
            UnityEngine.InputSystem.EnhancedTouch.EnhancedTouchSupport.Disable();
            DisposeGameplay();
            DisposeKeys();
            RemovePadCursor();
#if UNITY_EDITOR
            DisposeModelDebug();
#endif
        }

        public bool IsPresent => Pointer != null && !(Pointer is Touchscreen); // touch: no software cursor

        // A touchscreen reports a position with every press, so a press is answerable even though
        // there is no hover to draw a cursor at.
        public bool CanPoint => Pointer != null;
        public Vector2 ScreenPosition => Pointer?.position.ReadValue() ?? Vector2.zero;
        // Position stays live (the cursor is drawn from it); what moves or zooms anything is gated.
        public Vector2 Delta => InputGate.PointerBlocked ? Vector2.zero : Pointer?.delta.ReadValue() ?? Vector2.zero;
        public Vector2 Scroll => InputGate.PointerBlocked ? Vector2.zero : Mouse?.scroll.ReadValue() ?? Vector2.zero;

        public void WarpOsPointer(Vector2 screenPosition) {
            if (!Application.isEditor && !PadCursorOn) {
                Mouse?.WarpCursorPosition(screenPosition);
            }
        }
        /// <summary>A pad's X is the right click (TASK-863), except in travel where it is camp; the adapter sets it.</summary>
        internal bool PadXIsSecondary { get; set; } = true;

        /// <summary>The button of the pad in use an action is bound to (moved on the Controls page), or null.</summary>
        internal static ButtonControl PadButton(InputAction action) {
            foreach (InputControl control in action.controls) {
                if (control.device is Gamepad pad && pad == Gamepad.current && control is ButtonControl button) {
                    return button;
                }
            }
            return null;
        }

        IPointerButton IPointer.Primary => _primary;

        /// <summary>Whether any pointer button is down, read past <see cref="InputGate"/>: what ends its swallow.</summary>
        /// The frame of the release still counts: that release belongs to the swallowed press.
        internal bool AnyPointerHeldRaw => _primary.RawBusy || _secondary.RawBusy || AnyMouseButtonBusy();
        IPointerButton IPointer.Secondary => _secondary;

        private readonly System.Collections.Generic.List<PointerFinger> _fingers = new System.Collections.Generic.List<PointerFinger>();

        System.Collections.Generic.IReadOnlyList<PointerFinger> IPointer.Fingers {
            get {
                _fingers.Clear();
                if (InputGate.PointerBlocked) {
                    return _fingers;
                }
                // Enhanced Touch: Unity's polling API for several fingers (enabled in the constructor).
                foreach (UnityEngine.InputSystem.EnhancedTouch.Touch t in UnityEngine.InputSystem.EnhancedTouch.Touch.activeTouches) {
                    if (t.isInProgress) {
                        _fingers.Add(new PointerFinger(t.touchId, t.screenPosition, t.delta));
                    }
                }
                return _fingers;
            }
        }
    }

    public sealed partial class SystemInputSource : IGameplayInput {
        private InputAction _move, _look, _run, _ascend, _descend, _zoom;

        private void InitGameplay() {
            _move = new InputAction("Move", InputActionType.Value);
            _move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            _move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            _move.AddBinding("<Gamepad>/leftStick");   // binding 10: the Controls page's walk_stick row
            _move.expectedControlType = "Vector2";      // so that row takes a stick, never a button
            _look = new InputAction("Look", InputActionType.Value, binding: "<Mouse>/delta");
            _look.AddBinding("<Gamepad>/rightStick");
            _run = new InputAction("Run", InputActionType.Button, binding: "<Keyboard>/leftShift");
            _run.AddBinding("<Gamepad>/leftStickPress"); // L3 (TASK-863): LB is the first portrait
            _ascend = new InputAction("Ascend", InputActionType.Button, binding: "<Keyboard>/space");
            _descend = new InputAction("Descend", InputActionType.Button, binding: "<Keyboard>/leftCtrl");
            _zoom = new InputAction("Zoom", InputActionType.Value, binding: "<Mouse>/scroll/y");
            _move.Enable(); _look.Enable(); _run.Enable(); _ascend.Enable(); _descend.Enable(); _zoom.Enable();

            _revealCredits = new InputAction("RevealRareCredits", InputActionType.Button, binding: "<Keyboard>/n");
            _revealCredits.Enable();

            _toggleOverlay = new InputAction("ToggleCombatOverlay", InputActionType.Button, binding: "<Keyboard>/g");
            _toggleOverlay.Enable();

            // The Enhanced swing (TASK-1072): the middle button, or whatever the player moves it to.
            _swing = new InputAction("Swing", InputActionType.Button, binding: "<Mouse>/middleButton");
            _swing.Enable();


            _cheatKey = new InputAction("CheatCentral", InputActionType.Button, binding: "<Keyboard>/backquote");
            _cheatKey.Enable();
        }

        private void DisposeGameplay() {
            foreach (InputAction action in new[] {
                    _move, _look, _run, _ascend, _descend, _zoom, _revealCredits,
                    _toggleOverlay, _swing, _cheatKey }) {
                Release(action);
            }
        }

        // Disable before Dispose: Dispose alone leaves the monitor registered until the finalizer,
        // which is exactly the window the storm happened in.
        private static void Release(InputAction action) {
            if (action == null) {
                return;
            }
            action.Disable();
            action.Dispose();
        }

        // Nothing moves the party or the camera while the screen is changing (InputGate).
        public Vector2 Move => InputGate.IsBlocked ? Vector2.zero : _move.ReadValue<Vector2>();
        public Vector2 Look => InputGate.IsBlocked ? Vector2.zero : _look.ReadValue<Vector2>();
        public bool Run => _run.IsPressed();
        public float Vertical => InputGate.IsBlocked ? 0f : (_ascend.IsPressed() ? 1f : 0f) - (_descend.IsPressed() ? 1f : 0f);
        public float Zoom => InputGate.IsBlocked ? 0f : _zoom.ReadValue<float>();
        // A Shift let go in the same frame still counts: the world click fires on the button's release, and
        // a quick Shift+click lets Shift go with the button (owner, 2026-11-01: a Shift+click thrust).
        // The modifiers are actions too, so they can be moved (TASK-1080).
        public bool LeftShift => _leftShift.IsPressed() || _leftShift.WasReleasedThisFrame();
        public bool RightShift => _rightShift.IsPressed() || _rightShift.WasReleasedThisFrame();
        public bool Ctrl => _ctrl.IsPressed();
    }

    // Task 8: CreditsView's "hold N to reveal rare credits" Easter egg. Its own InputAction (created
    // in InitGameplay alongside the other self-owned actions) rather than IGameplayInput — a niche
    // cheat hold isn't gameplay movement, so it gets its own tiny seam (interface segregation).
    // The combat tactical overlay's G toggle. Its own action alongside the other self-owned ones,
    // and read as an EDGE: a held key must not strobe the overlay at frame rate.
    // Device reads the settings book's Controls page needs (TASK-1080), kept in the adapter.
    public sealed partial class SystemInputSource {
        /// <summary>Any mouse button down, or let go this frame.</summary>
        public static bool AnyMouseButtonBusy() {
            Mouse mouse = Mouse.current;
            if (mouse == null) return false;
            foreach (ButtonControl b in new[] {
                         mouse.leftButton, mouse.rightButton, mouse.middleButton, mouse.forwardButton, mouse.backButton }) {
                if (b.isPressed || b.wasReleasedThisFrame) return true;
            }
            return false;
        }

        /// <summary>The same key, however it is written: a hotkey's "#(m)" (the key that prints M) is "&lt;Keyboard&gt;/m"
        /// on a US layout, and a rebind always records the second form.</summary>
        internal static bool SameControl(string a, string b) {
            if (a == InputBindings.Unbound || b == InputBindings.Unbound) {
                return false;   // two cleared rows share nothing
            }
            if (string.Equals(a, b, System.StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
            InputControl ca = InputSystem.FindControl(a);
            return ca != null && ca == InputSystem.FindControl(b);
        }

        /// <summary>Delete, which clears the gamepad row that waits for a button.</summary>
        internal static bool ClearKeyPressed => Keyboard.current?.deleteKey.wasPressedThisFrame ?? false;

        /// <summary>A control path's own name on this machine ("M" for "&lt;Keyboard&gt;/m"), else the path's.</summary>
        public static string ControlName(string path) =>
            InputSystem.FindControl(path)?.displayName
            ?? InputControlPath.ToHumanReadableString(path, InputControlPath.HumanReadableStringOptions.OmitDevice);
    }

    public sealed partial class SystemInputSource : ICombatOverlayInput {
        private InputAction _toggleOverlay, _swing;

        public bool ToggleOverlayPressed => !InputGate.IsBlocked && (_toggleOverlay?.WasPressedThisFrame() ?? false);
        public bool SwingPressed => !InputGate.IsBlocked && (_swing?.WasPressedThisFrame() ?? false);
        public Vector2 Pan => InputGate.IsBlocked ? Vector2.zero : _pan.ReadValue<Vector2>();

        /// <summary>The bindings the Controls page remaps (TASK-1080).</summary>
        public System.Collections.Generic.IReadOnlyList<RebindSlot> RebindSlots { get; private set; }
    }

    public sealed partial class SystemInputSource : ICheatInput {
        private InputAction _revealCredits;

        public bool RevealRareCredits => _revealCredits.IsPressed();

        private InputAction _cheatKey;

        public bool CheatKeyPressed => !InputGate.IsBlocked && (_cheatKey?.WasPressedThisFrame() ?? false);
        public bool CheatKeyHeld => _cheatKey?.IsPressed() ?? false;
        public bool SkipChapterKeyPressed => !InputGate.IsBlocked && (_revealCredits?.WasPressedThisFrame() ?? false);

        public bool CheatChordHeld {
            get {
                Keyboard kb = Keyboard.current;
                return kb != null && GameData.Resources.World.CheatCentral.ModifiersMatch(
                    kb.rightShiftKey.isPressed, kb.leftAltKey.isPressed || kb.rightAltKey.isPressed,
                    kb.leftShiftKey.isPressed, kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed);
            }
        }
    }

#if UNITY_EDITOR
    // Editor-only: backs IModelDebugInput for the ModelDebugState viewer harness (Task 7). Never
    // registered/allocated in player builds — see InputCoreInstaller + RootLifetimeScope, which
    // exclude ModelDebugState itself from player builds too.
    public sealed partial class SystemInputSource : IModelDebugInput {
        private InputAction _dbgPrevModel, _dbgNextModel, _dbgPrevZone, _dbgNextZone, _dbgRotL, _dbgRotR;

        private void InitModelDebug() {
            _dbgPrevModel = new InputAction("DbgPrevModel", InputActionType.Button);
            _dbgPrevModel.AddBinding("<Keyboard>/leftBracket");
            _dbgPrevModel.AddBinding("<Keyboard>/comma");

            _dbgNextModel = new InputAction("DbgNextModel", InputActionType.Button);
            _dbgNextModel.AddBinding("<Keyboard>/rightBracket");
            _dbgNextModel.AddBinding("<Keyboard>/period");

            _dbgPrevZone = new InputAction("DbgPrevZone", InputActionType.Button);
            _dbgPrevZone.AddBinding("<Keyboard>/minus");
            _dbgPrevZone.AddBinding("<Keyboard>/numpadMinus");

            _dbgNextZone = new InputAction("DbgNextZone", InputActionType.Button);
            _dbgNextZone.AddBinding("<Keyboard>/equals");
            // numpadPlus was here and is now the SECONDARY pointer button, which is a real game
            // binding (getMouseOrKeyBoardClick @0x2ac56) rather than a development convenience. Bound to both, one
            // press would right-click the world and change zone at the same time; `equals` still
            // reaches this action.

            _dbgRotL = new InputAction("DbgRotateLeft", InputActionType.Button, binding: "<Keyboard>/leftArrow");
            _dbgRotR = new InputAction("DbgRotateRight", InputActionType.Button, binding: "<Keyboard>/rightArrow");

            _dbgPrevModel.Enable(); _dbgNextModel.Enable();
            _dbgPrevZone.Enable(); _dbgNextZone.Enable();
            _dbgRotL.Enable(); _dbgRotR.Enable();
        }

        private void DisposeModelDebug() {
            foreach (InputAction action in new[] {
                    _dbgPrevModel, _dbgNextModel, _dbgPrevZone, _dbgNextZone, _dbgRotL, _dbgRotR }) {
                Release(action);
            }
        }

        public bool PrevModel => _dbgPrevModel.WasPressedThisFrame();
        public bool NextModel => _dbgNextModel.WasPressedThisFrame();
        public bool PrevZone => _dbgPrevZone.WasPressedThisFrame();
        public bool NextZone => _dbgNextZone.WasPressedThisFrame();
        public bool RotateLeft => _dbgRotL.IsPressed();
        public bool RotateRight => _dbgRotR.IsPressed();
        public bool StepBack => _dbgRotL.WasPressedThisFrame();
        public bool StepOn => _dbgRotR.WasPressedThisFrame();
    }
#endif
}
