namespace BakAgain.UI.InGame {
    using System.Collections.Generic;
    using BakAgain.Core;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// Enhanced full-screen travel's HUD (spec 2026-10-08 §3), and the overhead map's: the REQ elements themselves,
    /// reparented into one container on the document root. Every element keeps its action id, so
    /// clicks go through InGameScreen's existing Primary/SecondaryAction. All geometry is in the
    /// theme (<c>.enhanced-hud*</c>); this class only moves elements and clears their inline REQ placement.
    /// It also owns what only the HUD shows: the portrait rings and the compass with its scrolls.
    /// </summary>
    /// <remarks>
    /// The container is added to the document root AFTER the canonical stage, so it sits above the
    /// world's click area (hotspot_192), which full-screen stretches over the whole window.
    /// </remarks>
    public sealed class EnhancedHudLayout {
        /// <summary>The REQ elements one screen's HUD moves: travel's REQ_MAIN or the map's REQ_MAP.</summary>
        public sealed class Elements {
            public string[] Portraits, Buttons, Arrows;
            /// <summary>The active-spell plaque and its runes: both screens draw it (map_runFullMapLoop @0x6d49f -> the original's UI_DrawActiveSpellSymbols @0x6d238).</summary>
            public bool SpellBar;
        }

        // Both REQs: follow-road is a Toggle, so it is toggle_19, not imagebutton_19.
        private static readonly string[] PortraitNames = { "hotspot_2", "hotspot_3", "hotspot_4" };
        private static readonly string[] ArrowNames = { "imagebutton_72", "imagebutton_80", "imagebutton_75", "imagebutton_77" };

        public static readonly Elements Travel = new() {
            Portraits = PortraitNames, Arrows = ArrowNames, SpellBar = true,
            Buttons = new[] { "toggle_19", "imagebutton_50", "imagebutton_46", "imagebutton_48", "imagebutton_18", "imagebutton_24" },
        };

        public static readonly Elements Map = new() {
            Portraits = PortraitNames, Arrows = ArrowNames, SpellBar = true,
            Buttons = new[] { "toggle_19", "imagebutton_33", "imagebutton_73", "imagebutton_81", "imagebutton_18", "imagebutton_50" },
        };

        /// <summary>Free room kept between the compass's scrolls and the portrait and button columns.</summary>
        private const float ColumnGap = 12f;

        private const string Compass = CompassView.WindowName;
        private const string SpellBar = SpellEffectCaptionView.PlaqueName;
        private const string SpellRunes = SpellEffectCaptionView.SymbolsName;

        private readonly VisualElement _root;
        private readonly Elements _elements;
        private readonly GameSession _session;
        private readonly Core.Services.GameClock _clock;
        private readonly float _statusFontFraction;
        private readonly System.Func<string> _place;
        private PortraitRingSet _rings;
        private float _pollClock;
        private VisualElement _hud;
        private EnhancedCompassBar _compass;
        private char _widestDigit;
        // Letting time pass while the party stands (inspect on the clock): where it stands, and the
        // part of a tick carried from frame to frame.
        private bool _waiting;
        private (int x, int y) _waitAt;
        private float _waitCarry;
        private const float WaitTicksPerSecond = Core.Services.GameClock.TicksPerHour / 8f;   // an hour in 8 s
        private bool _warned;
        private readonly MovedElements _moved = new();

        /// <param name="statusFontFraction">The status line's font size as a fraction of the window's height.</param>
        /// <param name="place">The town the party is at, shown after the hour (TASK-866); null for none.</param>
        public EnhancedHudLayout(VisualElement root, GameSession session, Core.Services.GameClock clock, float statusFontFraction,
                Elements elements, System.Func<string> place = null) {
            _place = place;
            _root = root;
            _elements = elements;
            _session = session;
            _clock = clock;
            _statusFontFraction = statusFontFraction;
        }

        public bool Applied => _hud != null;

        /// <summary>Whether the last <see cref="Sync"/> left the HUD in sight; chrome beside it follows this.</summary>
        public bool Shown { get; private set; }

        /// <summary>
        /// Once a frame: applied while <paramref name="wanted"/> (the world is full-window), reverted to
        /// the faithful REQ layout otherwise, and hidden while not <paramref name="shown"/> or while a
        /// dialog page is up (<see cref="DialogManager.PageOverTheWorld"/>). The rings
        /// follow their option; they and the status line are polled at 4 Hz.
        /// </summary>
        public void Sync(bool wanted, bool shown) {
            if (wanted && !Applied) {
                if (!Apply()) {
                    return;
                }
                _pollClock = 0f;
            } else if (!wanted) {
                Revert();
                return;
            }
            bool was = Shown;
            Shown = shown && !DialogManager.PageOverTheWorld;
            SetVisible(Shown);
            if (!Shown) {
                return;   // a spell cast on another screen then unrolls in sight, when the HUD is back
            }
            if (_session != null) _compass.Turn(unchecked((ushort)_session.Rotation));
            PassWaitingTime();
            _rings ??= new PortraitRingSet(_session, _elements.Portraits.Length, i => _root.Q(_elements.Portraits[i]));
            if (!was) {
                _rings.Refresh();
                _pollClock = 0f;
                return;   // the compass measures its text: it needs the layout of one frame in sight
            }
            // ponytail: 4 Hz poll; switch to a party-stats change event if one appears.
            _pollClock -= Time.unscaledDeltaTime;
            if (_pollClock > 0f) {
                return;
            }
            _pollClock = 0.25f;
            _rings.Refresh();
            if (_elements.SpellBar) _compass.ShowRunes(_root.Q(SpellRunes));
            if (_clock != null) {
                if (_widestDigit == default) _widestDigit = _compass.WidestDigit();
                string two = new string(_widestDigit, 2);
                _compass.ShowStatus(Status(_clock.Day.ToString(), _clock.HourOfDay.ToString(), _clock.MinuteOfHour.ToString("00")),
                    Status(two + _widestDigit, two, two), _place?.Invoke());
            }
        }

        /// <summary>Time starts or stops passing on the clock.</summary>
        public event System.Action<bool> WaitingChanged;

        private void SetWaiting(bool on) {
            if (on && (_clock == null || _session == null)) return;
            if (_waiting != on) WaitingChanged?.Invoke(on);
            _waiting = on;
            _waitCarry = 0f;
            if (on) _waitAt = (_session.PositionX, _session.PositionY);
            _compass?.ShowWaiting(on);
        }

        /// <summary>The clock runs on while the party stands; a step ends it. Paused while the HUD is out of sight.</summary>
        private void PassWaitingTime() {
            if (!_waiting) return;
            if ((_session.PositionX, _session.PositionY) != _waitAt) {
                SetWaiting(false);
                return;
            }
            _waitCarry += Time.deltaTime * WaitTicksPerSecond;
            long ticks = (long)_waitCarry;
            _waitCarry -= ticks;
            _clock.Advance(ticks);
        }

        private static string Status(string day, string hour, string minute) => GameData.Resources.Text.UiTemplates.Format(
            GameData.Resources.Text.UiTemplates.EnhancedStatusKey, ("day", day), ("hour", hour), ("minute", minute));

        private void RemoveRings() {
            _rings?.Remove();
            _rings = null;
        }

        /// <summary>
        /// Moves the elements into the HUD. False, with nothing moved, when one is missing (the
        /// compass is built asynchronously, so an early call can find it absent); warns once.
        /// </summary>
        public bool Apply() {
            if (Applied) return true;
            var all = new List<string>(_elements.Portraits);
            all.AddRange(_elements.Buttons);
            all.Add(Compass);
            if (_elements.SpellBar) {
                all.Add(SpellBar);
                all.Add(SpellRunes);
            }
            all.AddRange(_elements.Arrows);
            foreach (string name in all) {
                if (_root.Q(name) == null) {
                    if (!_warned) {
                        Debug.LogWarning($"EnhancedHud: REQ element '{name}' missing; keeping the faithful layout.");
                        _warned = true;
                    }
                    return false;
                }
            }

            _hud = new VisualElement { name = "enhanced-hud", pickingMode = PickingMode.Ignore };
            _hud.AddToClassList("enhanced-hud");
            VisualElement portraits = MovedElements.Box("enhanced-hud__portraits");
            VisualElement buttons = MovedElements.Box("enhanced-hud__buttons");
            VisualElement top = MovedElements.Box("enhanced-hud__top");
            _hud.Add(portraits); _hud.Add(buttons); _hud.Add(top);
            _root.Add(_hud);

            foreach (string n in _elements.Portraits) _moved.Move(_root.Q(n), portraits, "enhanced-hud__portrait", clearSize: true);
            // Buttons keep their REQ size: a button's face is its icon at native size (inline, re-applied
            // on every press). Each button sits in a theme-sized slot instead and is scaled to its height
            // (TASK-940), which a press re-applying the face does not touch.
            foreach (string n in _elements.Buttons) {
                VisualElement slot = MovedElements.Box("enhanced-hud__slot");
                buttons.Add(slot);
                _moved.Move(_root.Q(n), slot, "enhanced-hud__button", clearSize: false);
            }
            // The original's compass strip and spell plaque are out of sight: the Enhanced compass draws
            // the heading and the running spells its own way (TASK-1277), the spells from the plaque's row.
            VisualElement classic = MovedElements.Box("enhanced-hud__classic");
            _hud.Add(classic);
            _moved.Move(_root.Q(Compass), classic, "enhanced-hud__unseen", clearSize: false);
            if (_elements.SpellBar) {
                _moved.Move(_root.Q(SpellBar), classic, "enhanced-hud__unseen", clearSize: false);
                _moved.Move(_root.Q(SpellRunes), classic, "enhanced-hud__unseen", clearSize: false);
            }
            _compass = new EnhancedCompassBar();
            _compass.TimeInspected += () => SetWaiting(!_waiting);
            _widestDigit = default;
            top.Add(_compass.Root);
            foreach (string n in _elements.Arrows) _root.Q(n).style.display = DisplayStyle.None;

            // Square portraits from the theme's heights, buttons scaled to their slots' (aspect kept),
            // and the status font from the window height — sizes derived from layout data, not coordinates.
            _hud.RegisterCallback<GeometryChangedEvent>(_ => {
                if (_hud == null) return;
                foreach (VisualElement e in _hud.Query(className: "enhanced-hud__portrait").ToList()) e.style.width = e.resolvedStyle.height;
                foreach (VisualElement e in _hud.Query(className: "enhanced-hud__button").ToList()) {
                    float f = e.parent.resolvedStyle.height / e.resolvedStyle.height;
                    if (f > 0f && !float.IsInfinity(f)) e.style.scale = new Scale(new Vector2(f, f));
                }
                float middle = _hud.resolvedStyle.width * 0.5f;
                _compass.Fit(_hud.resolvedStyle.height * _statusFontFraction,
                    middle - portraits.layout.xMax - ColumnGap, buttons.layout.xMin - middle - ColumnGap);
            });
            return true;
        }

        public void Revert() {
            if (!Applied) return;
            RemoveRings();
            _moved.RestoreAll();
            foreach (string n in _elements.Arrows) {
                VisualElement a = _root.Q(n);
                if (a != null) a.style.display = StyleKeyword.Null;
            }
            SetWaiting(false);
            _compass.Dispose();
            _compass = null;
            _hud.RemoveFromHierarchy();
            _hud = null;
            Shown = false;
        }

        /// <summary>Hides the HUD without undoing it, e.g. while a dialog shows the world through its hole.</summary>
        private void SetVisible(bool visible) {
            // display, not visibility: the rings set their own visibility, which beats an inherited one.
            if (_hud != null) _hud.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
