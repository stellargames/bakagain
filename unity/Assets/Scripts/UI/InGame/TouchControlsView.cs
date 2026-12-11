namespace BakAgain.UI.InGame {
    using System.Collections.Generic;
    using BakAgain.UI.InputCore;
    using GameData.Resources.Layout;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// The Android touch aids (spec 2026-09-29-android-touch-aids-design.md in the private
    /// workspace): controls drawn in the pillarbox side bars only, each feeding a path the mouse
    /// already uses.
    /// </summary>
    /// <remarks>
    /// <para><b>Nothing here moves.</b> Pad buttons are named <c>touchpad_{actionId}</c>, which
    /// ClassicMovementDriver picks exactly like the REQ compass arrows, so a held pad repeats with the
    /// original's dead time (a finger is heard through UI Toolkit pointer events — see RegisterHold).
    /// A long-press anywhere is the right-click; this view tracks the finger for it (TouchDown /
    /// TouchTarget). Thrust and Swing raise <see cref="MeleeRequested"/> for the combat targeting to
    /// resolve through the mouse's click path; the grid button is the original's G key.</para>
    ///
    /// <para><b>Layout (owner's choice, 2026-10-01).</b> Travel: turning on the left thumb, walking
    /// on the right; Enhanced travel (owner, 2026-10-22, TASK-939/940): all four on the left, fitted
    /// into the band under the portraits (<see cref="PadBandTopOverride"/>). A fight: all four on the left, moving the combat cursor, and the buttons for the
    /// cell under it on the right. ponytail: flat stone-coloured fills, not the original's BICONS
    /// sprites — swap them in (UiElement.IconKeyForCombined) if the fills look out of place.</para>
    /// </remarks>
    public sealed class TouchControlsView : System.IDisposable {
        private const int Forward = 72, Back = 80, TurnLeft = 75, TurnRight = 77;
        private static readonly int[] PadIds = { Forward, Back, TurnLeft, TurnRight };

        private readonly TouchInputState _state;
        private readonly IPointer _pointer;
        private readonly TouchControlsLayout _layout;
        private readonly Dictionary<int, VisualElement> _pads = new Dictionary<int, VisualElement>();
        private readonly Dictionary<VisualElement, System.Action> _holdUnregister =
            new Dictionary<VisualElement, System.Action>();
        private VisualElement _root, _stage, _left, _right, _grid, _thrust, _swing, _move;
        private CursorContext _lastContext;
        private bool _lastAwaiting;
        private bool _lastCastAccepted;
        private bool _lastMoveAccepted;
        private VisualElement _panelRoot;
        private bool _inFight;
        private bool _enhancedFight;
        private bool _wasTouch;
        private bool _hidden;

        public TouchControlsView(TouchInputState state, IPointer pointer, TouchControlsLayout layout) {
            _state = state;
            _pointer = pointer;
            _layout = layout;
        }

        /// <summary>Thrust (true) or Swing (false) was asked for from the side bar.</summary>
        public event System.Action<bool> MeleeRequested;

        /// <summary>C3: the Move / Cast-here button — the ground click on the cursor's cell.</summary>
        public event System.Action MoveRequested;

        private bool IsTouch => _pointer != null && _pointer.CanPoint && !_pointer.IsPresent;

        /// <param name="documentRoot">The screen's document root: the side bars are its area outside <paramref name="stage"/>.</param>
        /// <param name="stage">The canonical 4:3 stage (CanonicalStage), untouched.</param>
        public void Build(VisualElement documentRoot, VisualElement stage) {
            _root = documentRoot;
            _stage = stage;
            _left = Bar("touch-left");
            _right = Bar("touch-right");
            foreach (int id in PadIds) {
                _pads[id] = Button($"touchpad_{id}", string.Empty, null);
                AddArrow(_pads[id], id);
                RegisterHold(_pads[id], id, reqArrow: false);
            }
            _grid = Button("touch-grid", "#", _state.RequestGridToggle);
            // Enhanced combat commits only through its Confirm (TASK-972): these stay silent there.
            _thrust = Button("touch-thrust", GameData.Resources.Text.UiStrings.Get("base:uistring:combat.weapon_table_thrust"), () => { if (!_enhancedFight) MeleeRequested?.Invoke(true); });
            _swing = Button("touch-swing", GameData.Resources.Text.UiStrings.Get("base:uistring:combat.weapon_table_swing"), () => { if (!_enhancedFight) MeleeRequested?.Invoke(false); });
            _move = Button("touch-move", GameData.Resources.Text.UiTemplates.Format(GameData.Resources.Text.UiTemplates.TouchMove), () => { if (!_enhancedFight) MoveRequested?.Invoke(); });
            _right.Add(_grid);
            _right.Add(_thrust);
            _right.Add(_swing);
            _right.Add(_move);
            _root.Add(_left);
            _root.Add(_right);
            _wasTouch = IsTouch;
            TrackPresses(_root.panel);
            _root.RegisterCallback<GeometryChangedEvent>(OnGeometry);
            Layout();
        }

        /// <summary>Per frame: follows the fight state and the active pointer.</summary>
        /// <remarks>Out of sight while a dialog page is up: its book fills the side bars.</remarks>
        /// <param name="enhancedFight">An Enhanced combat turn (TASK-972): its HUD owns the fight, so the
        /// pad's combat cursor and the Thrust / Swing / Move buttons are gone; the grid button stays.</param>
        public void Refresh(bool inFight, bool enhancedFight = false) {
            bool hidden = DialogManager.PageOverTheWorld;
            bool touch = IsTouch;
            float? bandTop = PadBandTopOverride?.Invoke();
            if (bandTop == _lastBandTop && inFight == _inFight && enhancedFight == _enhancedFight && touch == _wasTouch && hidden == _hidden
                && _state.CursorContext == _lastContext && _state.AwaitingTarget == _lastAwaiting
                && _state.CastAccepted == _lastCastAccepted && _state.MoveAccepted == _lastMoveAccepted) {
                return;
            }
            _lastBandTop = bandTop;
            _lastContext = _state.CursorContext;
            _lastAwaiting = _state.AwaitingTarget;
            _lastCastAccepted = _state.CastAccepted;
            _lastMoveAccepted = _state.MoveAccepted;
            _inFight = inFight;
            _enhancedFight = enhancedFight;
            _wasTouch = touch;
            _hidden = hidden;
            Layout();
        }

        // A finger on a pad or arrow, reported by UI Toolkit's own pointer events — the path the
        // owner's phone proved works (Examine) where the polled pointer never saw a held finger.
        // Touch only: a mouse on the desktop's arrows keeps its old behaviour exactly.
        private void RegisterHold(VisualElement e, int id, bool reqArrow) {
            if (_holdUnregister.ContainsKey(e)) {
                return;
            }
            EventCallback<PointerDownEvent> down = evt => {
                if (evt.pointerType != UnityEngine.UIElements.PointerType.touch) {
                    return;
                }
                _state.PressHold(id, reqArrow);
                if (!reqArrow) {
                    e.CapturePointer(evt.pointerId);   // a REQ arrow's Clickable captures it already
                }
            };
            EventCallback<PointerUpEvent> up = _ => _state.ReleaseHold(id);
            EventCallback<PointerCancelEvent> cancel = _ => _state.ReleaseHold(id);
            EventCallback<PointerCaptureOutEvent> lost = _ => _state.ReleaseHold(id);
            // TrickleDown: a REQ arrow's Clickable handles the press first in the bubble phase and
            // stops it there, so a bubble-phase listener never heard a held arrow (owner's phone,
            // 2026-09-30). The trickle-down phase reaches this element before the Clickable does.
            e.RegisterCallback(down, TrickleDown.TrickleDown);
            e.RegisterCallback(up, TrickleDown.TrickleDown);
            e.RegisterCallback(cancel, TrickleDown.TrickleDown);
            e.RegisterCallback(lost);
            _holdUnregister[e] = () => {
                e.UnregisterCallback(down, TrickleDown.TrickleDown);
                e.UnregisterCallback(up, TrickleDown.TrickleDown);
                e.UnregisterCallback(cancel, TrickleDown.TrickleDown);
                e.UnregisterCallback(lost);
                _state.ReleaseHold(id);
            };
        }

        private void RegisterReqArrows() {
            foreach (int id in PadIds) {
                VisualElement arrow = _root.Q($"imagebutton_{id}");
                if (arrow != null) {
                    RegisterHold(arrow, id, reqArrow: true);
                }
            }
        }

        /// <summary>A finger is down anywhere on the panel (UI Toolkit's events, not the polled pointer).</summary>
        /// <summary>The screen leaves room for the side bars, so a fight's Thrust / Swing / Move are on
        /// them. False on a 4:3 or squarer screen: there a tap acts as the mouse's click (TASK-1255).</summary>
        public bool BarsShown { get; private set; }

        public bool TouchDown { get; private set; }

        /// <summary>Where that finger is, in panel coordinates.</summary>
        public Vector2 TouchPosition { get; private set; }

        /// <summary>The element the finger went down on.</summary>
        public VisualElement TouchTarget { get; private set; }

        /// <summary>Counts presses, so a hold detector restarts on every new one even if a release was missed.</summary>
        public int PressSerial { get; private set; }

        private VisualElement _releaseWatch;

        // Panel-wide (every document shares the panel), so a press on a screen raised over this one
        // still drops a stale long-press suppression.
        private void TrackPresses(IPanel panel) {
            _panelRoot = panel?.visualTree;
            _panelRoot?.RegisterCallback<PointerDownEvent>(OnPressDown, TrickleDown.TrickleDown);
            _panelRoot?.RegisterCallback<PointerMoveEvent>(OnPressMove, TrickleDown.TrickleDown);
            _panelRoot?.RegisterCallback<PointerUpEvent>(OnPressUp, TrickleDown.TrickleDown);
            _panelRoot?.RegisterCallback<PointerCancelEvent>(OnPressCancel, TrickleDown.TrickleDown);
        }

        private void OnPressDown(PointerDownEvent e) {
            if (e.pointerType != UnityEngine.UIElements.PointerType.touch) {
                return;
            }
            TouchDown = true;
            TouchPosition = e.position;
            TouchTarget = e.target as VisualElement;
            PressSerial++;
            WatchReleaseOn(TouchTarget);
            _state.OnTouchPressStarted();
        }

        private void OnPressMove(PointerMoveEvent e) {
            if (e.pointerType == UnityEngine.UIElements.PointerType.touch) {
                TouchPosition = e.position;
            }
        }

        private void OnPressUp(PointerUpEvent e) {
            if (e.pointerType == UnityEngine.UIElements.PointerType.touch) {
                TouchDown = false;
            }
        }

        private void OnPressCancel(PointerCancelEvent e) => TouchDown = false;

        // A Clickable captures the pointer on down, and UI Toolkit then sends the release to that
        // element alone: the panel-level listener never heard a finger lift (emulator logcat,
        // 2026-10-01). So the release is also watched on the pressed element itself.
        private void WatchReleaseOn(VisualElement target) {
            UnwatchRelease();
            _releaseWatch = target;
            _releaseWatch?.RegisterCallback<PointerUpEvent>(OnTargetRelease, TrickleDown.TrickleDown);
            _releaseWatch?.RegisterCallback<PointerCancelEvent>(OnTargetCancel, TrickleDown.TrickleDown);
            _releaseWatch?.RegisterCallback<PointerCaptureOutEvent>(OnTargetCaptureOut);
        }

        private void UnwatchRelease() {
            _releaseWatch?.UnregisterCallback<PointerUpEvent>(OnTargetRelease, TrickleDown.TrickleDown);
            _releaseWatch?.UnregisterCallback<PointerCancelEvent>(OnTargetCancel, TrickleDown.TrickleDown);
            _releaseWatch?.UnregisterCallback<PointerCaptureOutEvent>(OnTargetCaptureOut);
            _releaseWatch = null;
        }

        private void OnTargetRelease(PointerUpEvent e) => TouchDown = false;

        private void OnTargetCancel(PointerCancelEvent e) => TouchDown = false;

        private void OnTargetCaptureOut(PointerCaptureOutEvent e) => TouchDown = false;

        private void OnGeometry(GeometryChangedEvent _) => Layout();

        /// <summary>
        /// Enhanced travel: all four pads on the left, fitted into the band from this fraction of the
        /// window height to its bottom (EnhancedTravelLayout.TouchPadBandTop). Null = the layout's
        /// split, turning left and walking right; a fight's caller passes null.
        /// </summary>
        public System.Func<float?> PadBandTopOverride { get; set; }

        private float? _lastBandTop;

        private void Layout() {
            if (_root == null) {
                return;
            }
            if (IsTouch) {
                RegisterReqArrows();
            }
            float h = _root.layout.height;
            float leftW = _stage.layout.x;
            float rightX = _stage.layout.xMax;
            float rightW = _root.layout.width - rightX;
            bool bars = !float.IsNaN(leftW) && !float.IsNaN(rightW)
                && leftW >= _layout.MinBarWidth && rightW >= _layout.MinBarWidth;
            bool show = IsTouch && bars && !_hidden;
            BarsShown = IsTouch && bars;
            Place(_left, 0, 0, leftW, h, show);
            Place(_right, rightX, 0, rightW, h, show);
            if (!show) {
                return;
            }

            // Travel: turning left, walking right. A fight: the four-way pad moves the cursor.
            // Enhanced travel: all four on the left, in the band, as the keyboard's inverted T.
            float? bandTop = _inFight ? null : PadBandTopOverride?.Invoke();
            foreach (KeyValuePair<int, VisualElement> kv in _pads) {
                bool walk = kv.Key == Forward || kv.Key == Back;
                VisualElement bar = walk && !_inFight && bandTop == null ? _right : _left;
                if (kv.Value.parent != bar) {
                    bar.Add(kv.Value);
                }
                float barW = bar == _left ? leftW : rightW;
                float cell;
                Vector2 centre, off;
                if (bandTop is float top) {
                    float bandH = h * (1f - top);
                    cell = _layout.PadSize * Mathf.Min(barW / 3f, bandH / 2f);
                    centre = new Vector2(barW / 2f, h * top + bandH / 2f);
                    off = kv.Key switch {
                        Forward => new Vector2(0, -cell / 2f),
                        Back => new Vector2(0, cell / 2f),
                        TurnLeft => new Vector2(-cell, cell / 2f),
                        _ => new Vector2(cell, cell / 2f),
                    };
                } else {
                    cell = barW * _layout.PadSize / 3f;
                    // A wide window makes the bars (and the pads, sized by bar width) bigger than the window is tall:
                    // keep the whole cluster inside it (a no-op at every aspect that already fit).
                    centre = new Vector2(barW / 2f, Mathf.Min(h * _layout.PadCentreY, h - 1.5f * cell));
                    off = kv.Key switch {
                        Forward => new Vector2(0, -cell),
                        Back => new Vector2(0, cell),
                        TurnLeft => new Vector2(-cell, 0),
                        _ => new Vector2(cell, 0),
                    };
                }
                Place(kv.Value, centre.x + off.x - cell / 2f, centre.y + off.y - cell / 2f, cell, cell, !_enhancedFight);
            }

            float bw = rightW * _layout.ButtonWidth;
            float bh = h * _layout.ButtonHeight;
            float bx = (rightW - bw) / 2f;
            // The buttons for the cell under the cursor — Thrust/Swing on a combatant, Move on
            // ground — renamed while a spell or item waits for a target, since the same clicks then
            // cast it.
            bool aids = _inFight && !_enhancedFight;
            bool onTarget = aids && _state.CursorContext == CursorContext.Target;
            bool onGround = aids && _state.CursorContext == CursorContext.Ground;
            bool casting = aids && _state.AwaitingTarget;
            // While a spell waits, a button appears only where the cast would land: a click
            // anywhere else commits nothing (TASK-823).
            bool castHere = casting && _state.CastAccepted;
            SetLabel(_thrust, casting ? GameData.Resources.Text.UiTemplates.Format(GameData.Resources.Text.UiTemplates.TouchCast)
                : GameData.Resources.Text.UiStrings.Get("base:uistring:combat.weapon_table_thrust"));
            SetLabel(_move, GameData.Resources.Text.UiTemplates.Format(casting ? GameData.Resources.Text.UiTemplates.TouchCastHere : GameData.Resources.Text.UiTemplates.TouchMove));
            Place(_thrust, bx, h * _layout.ThrustY, bw, bh, onTarget && (!casting || castHere));
            Place(_swing, bx, h * _layout.SwingY, bw, bh, onTarget && !casting);
            // Move only onto a cell the actor can reach, where the original shows its move marker.
            Place(_move, bx, h * _layout.ThrustY, bw, bh, onGround && (casting ? castHere : _state.MoveAccepted));
            // The grid button: a small square in the bar's top corner (owner, 2026-10-01: the grid
            // toggle should be much more unobtrusive).
            float gs = rightW * _layout.GridButtonSize;
            float m = rightW * _layout.GridButtonMargin;
            // Not in an Enhanced fight: there it sat under the phone HUD's sentence, and the HUD's camera
            // column carries the toggle (owner, 2026-10-29).
            Place(_grid, rightW - gs - m, m, gs, gs, _inFight && !_enhancedFight);
        }

        private static VisualElement Bar(string name) {
            var bar = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            bar.style.position = Position.Absolute;
            return bar;
        }

        private static VisualElement Button(string name, string label, System.Action onClick) {
            var b = new VisualElement { name = name, pickingMode = PickingMode.Position };
            b.AddToClassList("touch-button");
            b.style.position = Position.Absolute;
            b.Add(new Label(label) { pickingMode = PickingMode.Ignore });
            if (onClick != null) {
                b.RegisterCallback<ClickEvent>(_ => onClick());
            }
            return b;
        }

        private static void SetLabel(VisualElement button, string text) {
            Label label = button.Q<Label>();
            if (label != null) {
                label.text = text;
            }
        }

// A filled triangle at PadGlyphSize of the pad, in the caption colour: the ▲▼◀▶ glyphs come
        // from a fallback font that fills a quarter of its em, so no font size made them fill the pad.
        private void AddArrow(VisualElement pad, int id) {
            Label caption = pad.Q<Label>();
            caption.style.flexGrow = 1;
            caption.generateVisualContent += ctx => {
                Rect r = caption.contentRect;
                float half = Mathf.Min(r.width, r.height) * _layout.PadGlyphSize / 2f;
                Vector2 c = r.center;
                Vector2 tip = id switch {
                    Forward => Vector2.down,
                    Back => Vector2.up,
                    TurnLeft => Vector2.left,
                    _ => Vector2.right,
                };
                Vector2 side = new Vector2(-tip.y, tip.x);
                Painter2D p = ctx.painter2D;
                p.fillColor = caption.resolvedStyle.color;
                p.BeginPath();
                p.MoveTo(c + tip * half);
                p.LineTo(c - tip * half + side * half);
                p.LineTo(c - tip * half - side * half);
                p.ClosePath();
                p.Fill();
            };
        }

        private static void Place(VisualElement e, float x, float y, float w, float h, bool visible) {
            e.style.left = x;
            e.style.top = y;
            e.style.width = w;
            e.style.height = h;
            e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public void Dispose() {
            _root?.UnregisterCallback<GeometryChangedEvent>(OnGeometry);
            _panelRoot?.UnregisterCallback<PointerDownEvent>(OnPressDown, TrickleDown.TrickleDown);
            _panelRoot?.UnregisterCallback<PointerMoveEvent>(OnPressMove, TrickleDown.TrickleDown);
            _panelRoot?.UnregisterCallback<PointerUpEvent>(OnPressUp, TrickleDown.TrickleDown);
            _panelRoot?.UnregisterCallback<PointerCancelEvent>(OnPressCancel, TrickleDown.TrickleDown);
            _panelRoot = null;
            UnwatchRelease();
            foreach (System.Action undo in _holdUnregister.Values) {
                undo();
            }
            _holdUnregister.Clear();
            _left?.RemoveFromHierarchy();
            _right?.RemoveFromHierarchy();
            _root = null;
        }
    }
}
