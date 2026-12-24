namespace BakAgain.Tests.Editor.UI.InputCore {
    using System.Collections.Generic;
    using BakAgain.UI.InputCore;
    using NUnit.Framework;
    using UnityEngine.InputSystem;

    public class InputAdapterTests : InputTestFixture {
        private sealed class SpyCommands : IUiCommands {
            public readonly List<string> Calls = new List<string>();
            public void MoveFocus(NavDirection d) => Calls.Add("Move:" + d);
            public void Activate() => Calls.Add("Activate");
            public void Cancel() => Calls.Add("Cancel");
            public void Accelerator(char c) => Calls.Add("Accel:" + c);
            public void Skip(char key = '\0') => Calls.Add("Skip");
            public IInputLayer TopLayer { get; set; }
            public bool IsModal => false;
        }

        // ONE action asset for the whole fixture, disabled rather than destroyed at the end.
        //
        // Neither half is load-bearing for the mouse-move storm — that came from the PROJECT-WIDE
        // actions asset, which InputTestFixture copies per test and destroys at teardown, stranding
        // the copy's <Mouse>/position monitor (six tests, six strays). Unsetting the project-wide
        // reference fixed it; measured at 6 strays with it set and 0 without, this file unchanged.
        //
        // Kept anyway because it is the better shape: one asset per run instead of one per test, and
        // Disable() rather than Dispose(). Disable unregisters the monitors, which is the part that
        // matters; the generated Dispose() is Object.Destroy(asset) with no Disable in front of it,
        // and destroying an asset whose maps are still enabled is exactly how a stray is made.
        private SharedInputActions _actions;

        [OneTimeSetUp]
        public void CreateActions() => _actions = new SharedInputActions();

        [OneTimeTearDown]
        public void ReleaseActions() {
            _actions?.Actions?.Disable();
            _actions = null;
        }

        // The keys the adapter reads (TASK-1080): one source per test, released with the test.
        private SystemInputSource _keys;

        [TearDown]
        public void ReleaseKeys() {
            if (_keys != null) {
                InputBindings.Reset(_keys.RebindSlots);
                _keys.Dispose();
                _keys = null;
            }
        }

        // Started here so each test body just drives input.
        private InputAdapter StartedAdapter(IUiCommands spy) {
            _keys ??= new SystemInputSource();
            var adapter = new InputAdapter(spy, _actions, _keys);
            adapter.Start();
            return adapter;
        }

        private RebindSlot Slot(string id) => System.Linq.Enumerable.Single(_keys.RebindSlots, s => s.Id == id);

        // TASK-1080 (owner: "remap all actions"): the UI keys are actions of their own now.
        [Test]
        public void ActivateMovedToSpace_ActivatesOnSpace_AndEnterBecomesASkip() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                InputBindings.Set(_keys.RebindSlots, Slot("activate"), "<Keyboard>/space");
                Press(keyboard.spaceKey);
                adapter.Tick();
                CollectionAssert.AreEqual(new[] { "Activate" }, spy.Calls, "Space activates, and is not also a Skip");
                Release(keyboard.spaceKey);
                spy.Calls.Clear();
                Press(keyboard.enterKey);
                adapter.Tick();
                CollectionAssert.AreEqual(new[] { "Skip" }, spy.Calls, "Enter is just another key now");
            } finally {
                adapter.Dispose();
            }
        }

        [Test]
        public void CancelAndNextMoved_FollowTheirNewKeys() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                InputBindings.Set(_keys.RebindSlots, Slot("cancel"), "<Keyboard>/f2");
                InputBindings.Set(_keys.RebindSlots, Slot("next"), "<Keyboard>/f1");
                Press(keyboard.f2Key);
                adapter.Tick();
                Release(keyboard.f2Key);
                Press(keyboard.f1Key);
                adapter.Tick();
                CollectionAssert.AreEqual(new[] { "Cancel", "Move:Next" }, spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        [Test]
        public void NavigationMovedToALetter_MovesFocus_AndTheLetterTakesTheArrow() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                InputBindings.Set(_keys.RebindSlots, Slot("nav_up"), "<Keyboard>/i");
                Press(keyboard.iKey);
                adapter.Tick();
                CollectionAssert.AreEqual(new[] { "Move:Up" }, spy.Calls, "I moves up and is no longer hotkey I");
                Release(keyboard.iKey);
                spy.Calls.Clear();
                Press(keyboard.upArrowKey);
                adapter.Tick();
                CollectionAssert.AreEqual(new[] { "Accel:i" }, spy.Calls, "the swap gave hotkey I the up arrow");
            } finally {
                adapter.Dispose();
            }
        }

        [Test]
        public void AHotkeyMovedToAnotherKey_SendsItsLetterThere() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                InputBindings.Set(_keys.RebindSlots, Slot("hotkey_m"), "<Keyboard>/k");
                Press(keyboard.kKey);
                adapter.Tick();
                Release(keyboard.kKey);
                Press(keyboard.mKey);
                adapter.Tick();
                CollectionAssert.AreEqual(new[] { "Accel:m", "Accel:k" }, spy.Calls, "K and M swapped");
            } finally {
                adapter.Dispose();
            }
        }

        [Test]
        public void AMovedShift_StillTurnsTabAround_AndIsNotASkip() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                InputBindings.Set(_keys.RebindSlots, Slot("left_shift"), "<Keyboard>/f7");
                Press(keyboard.f7Key);
                adapter.Tick();
                Assert.IsEmpty(spy.Calls, "a modifier on its own does nothing");
                Press(keyboard.tabKey);
                adapter.Tick();
                CollectionAssert.AreEqual(new[] { "Move:Previous" }, spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        // The click Skip (cutscenes, dialogs) is the UI map's Click: it follows a moved click.
        [Test]
        public void AMovedClick_IsTheSkipClickToo() {
            InputSystem.AddDevice<Keyboard>();
            InputSystem.AddDevice<Mouse>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                InputBindings.Set(_keys.RebindSlots, Slot("select"), "<Mouse>/rightButton");
                CollectionAssert.Contains(PathsOf(_actions.Actions.UI.Click), "<Mouse>/rightButton");
                CollectionAssert.DoesNotContain(PathsOf(_actions.Actions.UI.Click), "<Mouse>/leftButton");
                CollectionAssert.Contains(PathsOf(_actions.Actions.UI.RightClick), "<Mouse>/leftButton");
            } finally {
                adapter.Dispose();
            }
            CollectionAssert.Contains(PathsOf(_actions.Actions.UI.Click), "<Mouse>/leftButton", "put back when the adapter goes");
        }

        // UI Toolkit's clicks come from the scene's InputSystemUIInputModule and its own asset: a moved click
        // and inspect reach it, and the shared asset is put back when the adapter goes.
        [Test]
        public void AMovedClickAndInspect_ReachTheSceneUiModule_AndArePutBack() {
            InputSystem.AddDevice<Keyboard>();
            InputSystem.AddDevice<Mouse>();
            var go = new UnityEngine.GameObject("ui", typeof(UnityEngine.EventSystems.EventSystem),
                typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
            var module = go.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            module.AssignDefaultActions();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                InputBindings.Set(_keys.RebindSlots, Slot("select"), "<Mouse>/rightButton");
                CollectionAssert.Contains(PathsOf(module.leftClick.action), "<Mouse>/rightButton");
                CollectionAssert.Contains(PathsOf(module.rightClick.action), "<Mouse>/leftButton");
            } finally {
                adapter.Dispose();
                CollectionAssert.Contains(PathsOf(module.leftClick.action), "<Mouse>/leftButton", "put back");
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static List<string> PathsOf(InputAction action) =>
            System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(action.bindings, b => b.effectivePath));

        [Test]
        public void TheKeypadPageAndEndKeys_FollowTheirNewKeys() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands {
                TopLayer = new ScreenInputLayer("screen", new NoTextScreen()),
            };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                InputBindings.Set(_keys.RebindSlots, Slot("nav_down_2"), "<Keyboard>/f3");
                InputBindings.Set(_keys.RebindSlots, Slot("page_up"), "<Keyboard>/f4");
                InputBindings.Set(_keys.RebindSlots, Slot("last"), "<Keyboard>/f5");
                foreach (UnityEngine.InputSystem.Controls.KeyControl key in new[] { keyboard.f3Key, keyboard.f4Key, keyboard.f5Key }) {
                    Press(key);
                    adapter.Tick();
                    Release(key);
                }
                CollectionAssert.AreEqual(new[] { "Move:Down", "Move:PageUp", "Move:Last" }, spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        [Test]
        public void Tab_PollsToMoveFocusNext() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                // Press() already runs one InputSystem.Update(); calling another would advance a frame
                // and clear wasPressedThisFrame before Tick() polls it. So poll right after the press.
                Press(keyboard.tabKey);
                adapter.Tick();
                Assert.Contains("Move:Next", spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        [Test]
        public void Letter_PollsToAccelerator() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                Press(keyboard.nKey);
                adapter.Tick();
                Assert.Contains("Accel:n", spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        // A REQ menu's '1'..'0' are scancodes 2..11 like any letter (TASK-796), so over a menu layer a
        // digit is an Accelerator. Elsewhere it stays the Skip that pages a dialog on.
        [Test]
        public void Digit_OverAMenuLayer_IsAnAccelerator_ElsewhereASkip() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands {
                TopLayer = new NavigableLayer("menu", CaptureMode.Passive, new List<NavWidget>(), null, null),
            };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                Press(keyboard.digit1Key);
                adapter.Tick();
                Assert.Contains("Accel:1", spy.Calls);

                spy.Calls.Clear();
                spy.TopLayer = new TravelLayer("travel", new List<NavWidget>(), null);
                Release(keyboard.digit1Key);
                Press(keyboard.digit1Key);
                adapter.Tick();
                Assert.Contains("Accel:1", spy.Calls, "the travel HUD's 1 is the first portrait (TASK-798)");

                spy.Calls.Clear();
                spy.TopLayer = null;
                Release(keyboard.digit1Key);
                Press(keyboard.digit1Key);
                adapter.Tick();
                Assert.Contains("Skip", spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        // TASK-863 (spec 2026-10-15-gamepad-menus-design): the pad's buttons, travel column.
        [Test]
        public void APad_InTravel_PressesTheHudButtons() {
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            var spy = new SpyCommands { TopLayer = new TravelLayer("travel", new List<NavWidget>(), null) };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                var expected = new (UnityEngine.InputSystem.Controls.ButtonControl Button, string Call)[] {
                    (pad.buttonWest, "Accel:e"), (pad.buttonNorth, "Accel:c"), (pad.selectButton, "Accel:m"),
                    (pad.startButton, "Accel:o"), (pad.leftShoulder, "Accel:1"), (pad.rightShoulder, "Accel:3"),
                };
                foreach ((UnityEngine.InputSystem.Controls.ButtonControl button, string call) in expected) {
                    spy.Calls.Clear();
                    Press(button);
                    adapter.Tick();
                    CollectionAssert.AreEqual(new[] { call }, spy.Calls, button.name);
                    Release(button);
                    adapter.Tick();
                }
            } finally {
                adapter.Dispose();
            }
        }

        // The travel pad buttons are Controls-page rows: one moved there is the one that camps.
        [Test]
        public void APad_InTravel_AMovedButtonCampsAndTheOldOneDoesNot() {
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            var spy = new SpyCommands { TopLayer = new TravelLayer("travel", new List<NavWidget>(), null) };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                InputBindings.Set(_keys.RebindSlots, Slot("pad_camp"), "<Gamepad>/rightTrigger");

                Press(pad.buttonWest);
                adapter.Tick();
                CollectionAssert.DoesNotContain(spy.Calls, "Accel:e", "the old button");
                Release(pad.buttonWest);
                adapter.Tick();

                Press(pad.rightTrigger);
                adapter.Tick();
                CollectionAssert.AreEqual(new[] { "Accel:e" }, spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        // Two pads attached: the one in use is read, whichever was plugged in first.
        [Test]
        public void TwoPads_TheOneInUseCamps() {
            InputSystem.AddDevice<Gamepad>();
            Gamepad used = InputSystem.AddDevice<Gamepad>();
            var spy = new SpyCommands { TopLayer = new TravelLayer("travel", new List<NavWidget>(), null) };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                Press(used.buttonWest);
                adapter.Tick();
                CollectionAssert.AreEqual(new[] { "Accel:e" }, spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        // The pointer on in travel: only a button that clicks with it loses its travel meaning.
        [TestCase("pad_camp", "<Gamepad>/rightTrigger", "rightTrigger", "Accel:e")]
        [TestCase("pad_inspect", "<Gamepad>/buttonNorth", "buttonNorth", null)]
        [TestCase("pad_inspect", "<Gamepad>/buttonNorth", "buttonWest", "Accel:e")]
        public void UnderThePointerInTravel_OnlyItsOwnButtonsAreHeldBack(string slot, string path, string pressed, string call) {
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            var spy = new SpyCommands { TopLayer = new TravelLayer("travel", new List<NavWidget>(), null) };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                InputBindings.Set(_keys.RebindSlots, Slot(slot), path);
                Press(pad.rightStickButton);
                adapter.Tick();
                Release(pad.rightStickButton);
                adapter.Tick();
                Assert.IsNotNull(PadCursor(), "the control: the pointer is on");
                spy.Calls.Clear();

                Press((UnityEngine.InputSystem.Controls.ButtonControl)pad[pressed]);
                adapter.Tick();
                CollectionAssert.AreEqual(call == null ? new string[0] : new[] { call }, spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        // 0.11.2 let a keyboard row take a pad button, and such a binding may be saved.
        [Test]
        public void ThePointerClicksWithEveryPadButtonBoundToActivate() {
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            var spy = new SpyCommands {
                TopLayer = new NavigableLayer("arena", CaptureMode.Passive, new List<NavWidget>(), null, null) { WantsPadCursor = true },
            };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                InputBindings.Set(_keys.RebindSlots, Slot("activate"), "<Gamepad>/buttonNorth");
                adapter.Tick();
                InputSystem.Update();
                Press(pad.buttonSouth);
                adapter.Tick();
                InputSystem.Update();
                Assert.IsTrue(PadCursor().leftButton.isPressed, "A still clicks");
            } finally {
                adapter.Dispose();
            }
        }

        // A finger's or a key's release, like a mouse button's, belongs to the press the cover swallowed.
        [Test]
        public void AKeypadClickHeldAcrossACover_IsNotReleasedOnTheNextScreen() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var owner = new UnityEngine.GameObject("Cover");
            bool covering = true;
            InputAdapter adapter = StartedAdapter(new SpyCommands());
            try {
                InputGate.AddSource(owner, () => covering);
                Press(keyboard.numpad5Key);
                adapter.Tick();
                covering = false;
                adapter.Tick();
                Release(keyboard.numpad5Key);
                adapter.Tick();
                Assert.IsFalse(((IPointer)_keys).Primary.ReleasedThisFrame, "the release is swallowed too");
                InputSystem.Update();
                adapter.Tick();
                Assert.IsFalse(InputGate.PointerBlocked, "and then the pointer is back");
            } finally {
                adapter.Dispose();
                UnityEngine.Object.DestroyImmediate(owner);
                InputGate.Reset();
            }
        }

        // The menu column, and with no keyboard at all (a phone with a pad).
        [Test]
        public void APad_InAMenu_TabsPagesAndSkips_WithNoKeyboardAttached() {
            foreach (InputDevice d in new List<InputDevice>(InputSystem.devices)) {
                if (d is Keyboard) {
                    InputSystem.RemoveDevice(d);
                }
            }
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            var spy = new SpyCommands {
                TopLayer = new NavigableLayer("menu", CaptureMode.Passive, new List<NavWidget>(), null, null),
            };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                var expected = new (UnityEngine.InputSystem.Controls.ButtonControl Button, string Call)[] {
                    (pad.rightShoulder, "Move:Next"), (pad.leftShoulder, "Move:Previous"),
                    (pad.leftTrigger, "Move:PageUp"), (pad.rightTrigger, "Move:PageDown"), (pad.startButton, "Skip"),
                };
                foreach ((UnityEngine.InputSystem.Controls.ButtonControl button, string call) in expected) {
                    spy.Calls.Clear();
                    Press(button);
                    adapter.Tick();
                    CollectionAssert.AreEqual(new[] { call }, spy.Calls, button.name);
                    Release(button);
                    adapter.Tick();
                }
            } finally {
                adapter.Dispose();
            }
        }

        // Where the screen turns pages (the inventory's members) LB/RB do that, and Tab still walks the widgets.
        [Test]
        public void APadsShoulders_StepAScreenThatTurnsPages_TabDoesNot() {
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var steps = new List<int>();
            var spy = new SpyCommands {
                TopLayer = new NavigableLayer("menu", CaptureMode.Passive, new List<NavWidget>(), null, null) { PadStep = steps.Add },
            };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                foreach (UnityEngine.InputSystem.Controls.ButtonControl button in new[] { pad.rightShoulder, pad.leftShoulder }) {
                    Press(button);
                    adapter.Tick();
                    Release(button);
                    adapter.Tick();
                }
                CollectionAssert.AreEqual(new[] { 1, -1 }, steps);
                CollectionAssert.IsEmpty(spy.Calls);

                Press(keyboard.tabKey);
                adapter.Tick();
                Release(keyboard.tabKey);
                CollectionAssert.AreEqual(new[] { "Move:Next" }, spy.Calls);
                Assert.AreEqual(2, steps.Count);
            } finally {
                adapter.Dispose();
            }
        }

        // X is the right click in a menu (examine), and in travel only the camp button.
        [Test]
        public void APadsX_IsTheSecondaryInMenus_NotInTravel() {
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            var spy = new SpyCommands {
                TopLayer = new NavigableLayer("menu", CaptureMode.Passive, new List<NavWidget>(), null, null),
            };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                IPointer pointer = _keys;
                Press(pad.buttonWest);
                adapter.Tick();
                Assert.IsTrue(pointer.Secondary.IsDown, "menu: X holds the secondary button");
                Release(pad.buttonWest);
                adapter.Tick();

                spy.TopLayer = new TravelLayer("travel", new List<NavWidget>(), null);
                adapter.Tick();
                Press(pad.buttonWest);
                adapter.Tick();
                Assert.IsFalse(pointer.Secondary.IsDown, "travel: X is camp only");
                Release(pad.buttonWest);
            } finally {
                adapter.Dispose();
            }
        }

        private static Mouse PadCursor() {
            foreach (InputDevice d in InputSystem.devices) {
                if (d is Mouse m && d.name.StartsWith("PadCursor")) {
                    return m;
                }
            }
            return null;
        }

        // On a pointer-only screen the pad drives a mouse: the stick moves it, A is its left button and
        // does not also Activate, X its right button.
        [Test]
        public void APointerOnlyScreen_GetsThePadCursor_AndAClicksWithIt() {
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            var spy = new SpyCommands {
                TopLayer = new NavigableLayer("arena", CaptureMode.Passive, new List<NavWidget>(), null, null) { WantsPadCursor = true },
            };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                adapter.Tick();
                InputSystem.Update();
                Mouse cursor = PadCursor();
                Assert.IsNotNull(cursor, "the cursor is on by itself");
                float x0 = cursor.position.ReadValue().x;
                Set(pad.leftStick, new UnityEngine.Vector2(1, 0));
                spy.Calls.Clear();
                for (int i = 0; i < 3; i++) {
                    adapter.Tick();
                    InputSystem.Update();
                }
                Assert.Greater(cursor.position.ReadValue().x, x0, "the stick moves it");
                CollectionAssert.DoesNotContain(spy.Calls, "Move:Right", "and not the focus");
                Set(pad.leftStick, UnityEngine.Vector2.zero);
                Press(pad.buttonSouth);
                adapter.Tick();
                InputSystem.Update();
                Assert.IsTrue(cursor.leftButton.isPressed, "A is the left button");
                Assert.IsTrue(((IPointer)_keys).Primary.IsDown);
                CollectionAssert.DoesNotContain(spy.Calls, "Activate");
                Release(pad.buttonSouth);
                Press(pad.buttonWest);
                adapter.Tick();
                InputSystem.Update();
                Assert.IsTrue(cursor.rightButton.isPressed, "X is the right button");
                Release(pad.buttonWest);
            } finally {
                adapter.Dispose();
            }
        }

        // The pad cursor takes the stick, not the d-pad: on a screen with focus targets and the cursor on
        // (R3 in the inventory), the d-pad still moves the focus (release review, TASK-1254).
        [Test]
        public void UnderThePadCursor_TheDpadStillMovesTheFocus_TheStickDoesNot() {
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            var spy = new SpyCommands {
                TopLayer = new NavigableLayer("arena", CaptureMode.Passive, new List<NavWidget>(), null, null) { WantsPadCursor = true },
            };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                adapter.Tick();
                InputSystem.Update();
                Assert.IsNotNull(PadCursor(), "the control: the cursor is on");
                spy.Calls.Clear();
                Press(pad.dpad.right);
                adapter.Tick();
                Release(pad.dpad.right);
                CollectionAssert.Contains(spy.Calls, "Move:Right", "the d-pad moves the focus");
                spy.Calls.Clear();
                Set(pad.leftStick, new UnityEngine.Vector2(1, 0));
                adapter.Tick();
                InputSystem.Update();
                CollectionAssert.DoesNotContain(spy.Calls, "Move:Right", "the stick moves the cursor only");
                Set(pad.leftStick, UnityEngine.Vector2.zero);
            } finally {
                adapter.Dispose();
            }
        }

        // LB is "previous group", as RB is "next": on a text screen it must not delete a letter the way
        // the keyboard's Backspace (the same action) does (release review, TASK-1254).
        [Test]
        public void OnATextScreen_LbGoesBack_AndBackspaceStillDeletes() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            var spy = new SpyCommands();
            var screen = new TextScreen();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                spy.TopLayer = new ScreenInputLayer("save", screen);
                adapter.Tick();
                Press(keyboard.backspaceKey);
                adapter.Tick();
                Release(keyboard.backspaceKey);
                CollectionAssert.AreEqual(new[] { EditKey.Backspace }, screen.Edits, "the control: Backspace deletes");
                spy.Calls.Clear();
                Press(pad.leftShoulder);
                adapter.Tick();
                Release(pad.leftShoulder);
                CollectionAssert.AreEqual(new[] { EditKey.Backspace }, screen.Edits, "LB deletes nothing");
                CollectionAssert.Contains(spy.Calls, "Move:Previous", "LB goes back a group");
            } finally {
                adapter.Dispose();
            }
        }

        [Test]
        public void R3_FlipsThePadCursor_ForThatScreen() {
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            var inventory = new NavigableLayer("inventory", CaptureMode.Passive, new List<NavWidget>(), null, null);
            var spy = new SpyCommands { TopLayer = inventory };
            InputAdapter adapter = StartedAdapter(spy);
            try {
                adapter.Tick();
                Assert.IsNull(PadCursor(), "off where focus works");
                Press(pad.rightStickButton);
                adapter.Tick();
                Release(pad.rightStickButton);
                Assert.IsNotNull(PadCursor(), "R3 turns it on");
                Press(pad.buttonSouth);
                adapter.Tick();
                CollectionAssert.DoesNotContain(spy.Calls, "Activate", "A is the cursor's button now");
                Release(pad.buttonSouth);
                spy.TopLayer = new NavigableLayer("other", CaptureMode.Passive, new List<NavWidget>(), null, null);
                adapter.Tick();
                Assert.IsNull(PadCursor(), "a new screen starts from its own default");
                Press(pad.buttonSouth);
                CollectionAssert.Contains(spy.Calls, "Activate", "and A activates again");
                Release(pad.buttonSouth);
                spy.TopLayer = inventory;
                adapter.Tick();
                Assert.IsNotNull(PadCursor(), "back on the inventory, its flip still holds");
            } finally {
                adapter.Dispose();
            }
        }

        [Test]
        public void Run_IsOnTheLeftStickPress_NotTheLeftShoulder() {
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            _keys ??= new SystemInputSource();
            IGameplayInput gameplay = _keys;
            Press(pad.leftShoulder);
            Assert.IsFalse(gameplay.Run, "LB is the first portrait now");
            Release(pad.leftShoulder);
            Press(pad.leftStickButton);
            Assert.IsTrue(gameplay.Run);
            Release(pad.leftStickButton);
        }

        [Test]
        public void SubmitAction_RaisesActivate() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                // DefaultInputActions binds UI/Submit to Enter.
                Press(keyboard.enterKey);
                InputSystem.Update();
                Assert.Contains("Activate", spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        [Test]
        public void CancelAction_RaisesCancel() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                // DefaultInputActions binds UI/Cancel to Escape.
                Press(keyboard.escapeKey);
                InputSystem.Update();
                Assert.Contains("Cancel", spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        // The original's dialog poll returns every scancode it reads except the four arrows, so a key
        // with no other UI meaning has to reach full-frame layers as Skip — Space is the one a player
        // actually presses to page a dialog, and before this it did nothing at all.
        [Test]
        public void UnclaimedKey_PollsToSkip() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                Press(keyboard.spaceKey);
                adapter.Tick();
                Assert.Contains("Skip", spy.Calls);
            } finally {
                adapter.Dispose();
            }
        }

        // The four arrows are the exception the original names (PollDialogInput @0x48298 discards them), and
        // here they are already the Navigate map's MoveFocus — a second Skip for the same press would
        // page a dialog the arrow is supposed to leave alone.
        [Test]
        public void Arrow_DoesNotAlsoSkip() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                Press(keyboard.upArrowKey);
                adapter.Tick();
                Assert.IsFalse(spy.Calls.Contains("Skip"), "an arrow is MoveFocus, never Skip");
            } finally {
                adapter.Dispose();
            }
        }

        [Test]
        public void Click_FiresSkipOnRelease_NotOnPress() {
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            var spy = new SpyCommands(); // TopLayer stays null (unchanged) across press+release
            InputAdapter adapter = StartedAdapter(spy);
            try {
                Press(mouse.leftButton);
                InputSystem.Update();
                Assert.IsFalse(spy.Calls.Contains("Skip"), "no Skip on press");
                Release(mouse.leftButton);
                InputSystem.Update();
                Assert.Contains("Skip", spy.Calls, "Skip on release when the top layer is unchanged");
            } finally {
                adapter.Dispose();
            }
        }

        [Test]
        public void Click_DoesNotSkip_WhenTopLayerChangedBetweenPressAndRelease() {
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            var spy = new SpyCommands();
            var layerA = new FakeInputLayer("a", CaptureMode.Exclusive);
            var layerB = new FakeInputLayer("b", CaptureMode.Exclusive);
            InputAdapter adapter = StartedAdapter(spy);
            try {
                // Press while layer A is on top, then the top changes to B (e.g. the prior screen closed
                // and a new one opened) before the release — a carried-over release must NOT skip.
                spy.TopLayer = layerA;
                Press(mouse.leftButton);
                InputSystem.Update();
                spy.TopLayer = layerB;
                Release(mouse.leftButton);
                InputSystem.Update();
                Assert.IsFalse(spy.Calls.Contains("Skip"), "carried-over release must not skip");
            } finally {
                adapter.Dispose();
            }
        }
    
        private sealed class NoTextScreen : IScreenInput {
            public bool WantsText => false;
            public bool OnDirection(NavDirection dir, bool ctrl) => false;
            public bool OnTab(bool shift) => false;
            public void OnText(char c) { }
            public bool OnEdit(EditKey key) => false;
            public void OnSubmit() { }
            public void OnCancel() { }
        }

        private sealed class TextScreen : IScreenInput {
            public readonly System.Text.StringBuilder Typed = new();
            public bool WantsText => true;
            public bool OnDirection(NavDirection dir, bool ctrl) => false;
            public bool OnTab(bool shift) => false;
            public readonly List<EditKey> Edits = new();
            public void OnText(char c) => Typed.Append(c);
            public bool OnEdit(EditKey key) { Edits.Add(key); return true; }
            public void OnSubmit() { }
            public void OnCancel() { }
        }

        // The Linux player loses the first key event after text input switches on: its press arrives,
        // its text never does, so the first letter of every save name was dropped (TASK-1251).
        [Test]
        public void TheFirstKeyOnATextScreenTypesItsLetterWhenItsTextNeverArrives() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            var screen = new TextScreen();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                spy.TopLayer = new ScreenInputLayer("save", screen);
                adapter.Tick();
                Press(keyboard.kKey);                       // the press, and no text event
                adapter.Tick();
                Release(keyboard.kKey);
                adapter.Tick();
                Press(keyboard.mKey, queueEventOnly: true); // later keys bring their own text
                InputSystem.QueueTextEvent(keyboard, 'm');
                InputSystem.Update();
                adapter.Tick();
                Assert.AreEqual("km", screen.Typed.ToString());
            } finally {
                adapter.Dispose();
                UnityEngine.Input.imeCompositionMode = UnityEngine.IMECompositionMode.Auto;
            }
        }

        // The key that opens the screen (an accelerator letter) is pressed in the frame text input
        // turns on; it is not the owed first key and must not be typed.
        [Test]
        public void TheKeyThatOpensATextScreenIsNotTyped() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            var screen = new TextScreen();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                Press(keyboard.sKey);
                spy.TopLayer = new ScreenInputLayer("save", screen);
                adapter.Tick();
                Assert.AreEqual("", screen.Typed.ToString());
            } finally {
                adapter.Dispose();
                UnityEngine.Input.imeCompositionMode = UnityEngine.IMECompositionMode.Auto;
            }
        }

        // Where the platform does send the first key's text, nothing is added to it.
        [Test]
        public void TheFirstKeyOnATextScreenIsNotDoubledWhenItsTextArrives() {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            var screen = new TextScreen();
            InputAdapter adapter = StartedAdapter(spy);
            try {
                spy.TopLayer = new ScreenInputLayer("save", screen);
                adapter.Tick();
                Press(keyboard.kKey, queueEventOnly: true);
                InputSystem.QueueTextEvent(keyboard, 'k');
                InputSystem.Update();
                adapter.Tick();
                Assert.AreEqual("k", screen.Typed.ToString());
            } finally {
                adapter.Dispose();
                UnityEngine.Input.imeCompositionMode = UnityEngine.IMECompositionMode.Auto;
            }
        }

        // The Linux player drops every typed character until the legacy imeCompositionMode is On:
        // its SDL layer gates text on it, and Keyboard.SetIMEEnabled does not reach it (TASK-1058).
        [Test]
        public void ATextScreenSwitchesTextInputOnAndLeavingItSwitchesItBack() {
            InputSystem.AddDevice<Keyboard>();
            var spy = new SpyCommands();
            InputAdapter adapter = StartedAdapter(spy);
            // A Play session stopped on a text screen leaves it on in the Editor.
            UnityEngine.Input.imeCompositionMode = UnityEngine.IMECompositionMode.Auto;
            try {
                adapter.Tick();
                Assert.AreEqual(UnityEngine.IMECompositionMode.Auto, UnityEngine.Input.imeCompositionMode);
                spy.TopLayer = new ScreenInputLayer("save", new TextScreen());
                adapter.Tick();
                Assert.AreEqual(UnityEngine.IMECompositionMode.On, UnityEngine.Input.imeCompositionMode);
                spy.TopLayer = null;
                adapter.Tick();
                Assert.AreEqual(UnityEngine.IMECompositionMode.Auto, UnityEngine.Input.imeCompositionMode);
            } finally {
                adapter.Dispose();
                UnityEngine.Input.imeCompositionMode = UnityEngine.IMECompositionMode.Auto;
            }
        }
    }
}
