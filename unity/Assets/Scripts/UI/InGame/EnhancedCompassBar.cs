namespace BakAgain.UI.InGame {
    using System.Collections.Generic;
    using System.Linq;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// The Enhanced HUD's compass (TASK-1277): a stone band in the middle of the top edge with the
    /// directions engraved on it, and a parchment scroll coming out from behind it on either side —
    /// day, hour and town on the right, the running spells' symbols on the left.
    /// </summary>
    /// <remarks>
    /// Owner's rules (2026-12-12): the right scroll keeps room for the widest day and hour, so a clock
    /// change never moves it; a new town resizes it so slowly that it draws no attention. The left
    /// one is quick: a spell starting or ending should be noticed. Speeds are the theme's
    /// (<c>.enhanced-compass*</c>).
    /// </remarks>
    public sealed class EnhancedCompassBar {
        public const string RightName = "enhanced-compass-right", LeftName = "enhanced-compass-left";
        public const string TimeName = "enhanced-hud-status", PlaceName = "enhanced-compass-place";

        private static readonly string[] Directions = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        private static readonly float[] TickDegrees = { 13.5f, 22.5f, 31.5f };   // between two letters, clear of both
        private const float AngleSpread = 1.1f;   // how fast the drum's face turns away towards the ends
        private const float PlaceRoomEm = 6.6f;   // "Questor's View"; the one longer name is drawn smaller
        private const float OpeningSeconds = 1.5f;
        private const float RunesHeldSeconds = 0.6f;
        private const float DoubleTapSeconds = 0.4f;   // what was last seen, before a change unrolls
        private const string StillClass = "enhanced-compass--still";
        private const long QuickMs = 350;         // the left scroll's transition in the theme
        // Kept from one HUD to the next: the symbols last shown, and at most nine small textures.
        private static readonly List<string> LastSeen = new();
        private static bool _seenAny;   // false: a game was just loaded, what runs in it is simply there
        private static readonly Dictionary<string, Texture2D> RuneArt = new();
        private static readonly Color Steel = new Color32(186, 192, 208, 255);
        private static readonly Color Copper = new Color32(211, 138, 96, 255);

        private readonly VisualElement _window, _ticks, _right, _left, _runes, _divider;
        private readonly VisualElement[] _letters = new VisualElement[Directions.Length];
        private readonly Label _time, _place;
        private readonly List<string> _shownRunes = new();
        private float _bearing = float.NaN;
        private float _opened = float.NaN;
        private float _roomRight = float.PositiveInfinity;
        private string _shownPlace = "";
        private string _widest;
        private float _timeWidth;

        public VisualElement Root { get; }

        /// <summary>A double click or tap on the day-and-hour scroll: the player asked to let time pass, or stop.</summary>
        public event System.Action TimeDoubleTapped;

        /// <summary>Inks the clock red while time is passing with the party standing still.</summary>
        public void ShowWaiting(bool on) => _time.EnableInClassList("enhanced-compass__label--waiting", on);

        public EnhancedCompassBar() {
            Root = Box("enhanced-compass", null);
            // The scrolls first: the band lies over the ends they come out of.
            _left = Scroll(LeftName, "enhanced-compass__scroll--left");
            _right = Scroll(RightName, "enhanced-compass__scroll--right");
            _runes = Box("enhanced-compass__runes", _left[0]);
            VisualElement text = Box("enhanced-compass__text", _right[0]);
            _time = Text(TimeName, text);
            _divider = Box("enhanced-compass__divider", text);
            _place = Text(PlaceName, text);
            _left.visible = false;
            // Own timing: UI Toolkit's clickCount misreports (see DragGestureManipulator), and this covers touch.
            _right.pickingMode = PickingMode.Position;
            float lastDown = float.NegativeInfinity;
            _right.RegisterCallback<PointerDownEvent>(e => {
                e.StopPropagation();
                if (Time.unscaledTime - lastDown < DoubleTapSeconds) {
                    lastDown = float.NegativeInfinity;
                    TimeDoubleTapped?.Invoke();
                } else {
                    lastDown = Time.unscaledTime;
                }
            });

            VisualElement band = Box("enhanced-compass__band", Root);
            band.style.backgroundImage = EnhancedArt.Load("compass-band");
            _window = Box("enhanced-compass__window", band);
            _ticks = Box("enhanced-compass__ticks", _window);
            _ticks.generateVisualContent += DrawTicks;
            for (int i = 0; i < Directions.Length; i++) {
                VisualElement letter = _letters[i] = Box("enhanced-compass__letter", _window);
                // Engraved: the dark upper edge under the face, the lit lower edge as its text shadow.
                foreach (string cls in new[] { "enhanced-compass__cut", "enhanced-compass__face" }) {
                    var l = new Label(Directions[i]) { pickingMode = PickingMode.Ignore };
                    l.AddToClassList(cls);
                    l.EnableInClassList("enhanced-compass__north", i == 0);
                    l.EnableInClassList("enhanced-compass__between", i % 2 == 1);
                    if (GameFonts.Hand != null) l.style.unityFontDefinition = FontDefinition.FromSDFFont(GameFonts.Hand);
                    letter.Add(l);
                }
            }
            Box("enhanced-compass__pointer", band).generateVisualContent += DrawPointer;
            _left.AddToClassList(StillClass);
            _right.AddToClassList(StillClass);
        }

        /// <summary>Turns the drum to the party's heading (65536 = a full turn, counter to the compass).</summary>
        public void Turn(ushort heading) {
            float bearing = (360f - heading * 360f / 65536f) % 360f;
            float half = _window.resolvedStyle.width * 0.5f;
            if (bearing == _bearing || !(half > 0f)) return;
            _bearing = bearing;
            for (int i = 0; i < _letters.Length; i++) {
                bool seen = Project(i * 45f, half, out float x, out float facing, out float light);
                _letters[i].visible = seen;
                if (!seen) continue;
                _letters[i].style.translate = new Translate(x, 0);
                _letters[i].style.scale = new Scale(new Vector2(facing, 1f));
                _letters[i].style.opacity = light;
            }
            _ticks.MarkDirtyRepaint();
        }

        /// <summary>Where a bearing sits on the drum: its offset from the middle, how far it is turned
        /// to the player (1 = square on) and how lit it is. False when it is round the back.</summary>
        private bool Project(float degrees, float half, out float x, out float facing, out float light) {
            float angle = Mathf.DeltaAngle(_bearing, degrees) * AngleSpread;
            float r = angle * Mathf.Deg2Rad;
            x = half * Mathf.Sin(r);
            facing = Mathf.Cos(r);
            light = Mathf.Clamp01(facing * facing * 1.25f);   // the drum darkens as it turns away
            return Mathf.Abs(angle) < 85f;
        }

        /// <summary>Day, hour and town. Four times a second while the HUD is in sight.</summary>
        /// <param name="widest">The same line with every digit the widest one, see <see cref="WidestDigit"/>.</param>
        public void ShowStatus(string time, string widest, string place) {
            if (float.IsNaN(_opened)) _opened = Time.unscaledTime;
            // The town's tables and the symbols load in the background: what comes in while the HUD is
            // still opening was already so, and is just there.
            bool still = Time.unscaledTime - _opened < OpeningSeconds;
            _right.EnableInClassList(StillClass, still);

            place ??= "";
            if (_time.text != time) _time.text = time;
            float em = _time.resolvedStyle.fontSize;
            if (_widest != widest + em) {
                _timeWidth = Mathf.Ceil(Measure(_time, widest));
                _time.style.width = _timeWidth;
                _widest = _timeWidth > 0f ? widest + em : null;
            }
            // Another town: the scroll rolls up over the old name first, then out over the new one.
            float closed = _timeWidth;
            if (_shownPlace != place && (_shownPlace == "" || still || _right.resolvedStyle.width <= closed + Padding(_right) + 1f)) {
                _shownPlace = place;
                _place.text = place;
            }
            bool named = place != "" && _shownPlace == place;
            float open = closed;
            if (_shownPlace != "") {
                float gap = _divider.resolvedStyle.width + _divider.resolvedStyle.marginLeft + _divider.resolvedStyle.marginRight;
                float name = Mathf.Ceil(Measure(_time, _shownPlace));   // the clock's label: the same style, at full size
                float room = _roomRight - closed - gap - Padding(_right);
                float fit = name > room && room > 0f ? room / name : 1f;
                _place.style.fontSize = em * fit;
                open += gap + name * fit;
            }
            if (_timeWidth > 0f) _right.style.width = (named ? open : closed) + Padding(_right);
        }

        /// <summary>The digit the font draws widest: room for it is room for any clock.</summary>
        public char WidestDigit() => "0123456789".OrderByDescending(d => Measure(_time, new string(d, 8))).First();

        /// <summary>Follows the symbols in <paramref name="source"/> (the Classic plaque's row), smoothed.</summary>
        /// <remarks>
        /// The HUD is rebuilt whenever another screen has been up, and that is where spells are cast and
        /// hours slept away: so it opens with what the player last saw here, and the change is then seen.
        /// </remarks>
        public void ShowRunes(VisualElement source) {
            if (source?.userData == null) return;   // the plaque has not read the spells yet
            foreach (VisualElement r in source.Children()) {
                if (!RuneArt.TryGetValue(r.name, out Texture2D art) || art == null) {
                    Texture2D symbol = r.style.backgroundImage.value.sprite.texture;
                    // A copy of a mod's picture: the original goes with the plaque that loaded it.
                    RuneArt[r.name] = r.ClassListContains(SpellEffectCaptionView.ModPictureClass)
                        ? Object.Instantiate(symbol) : ResourceManagement.Converters.GlyphSmoother.Smooth(symbol);
                }
            }
            bool still = float.IsNaN(_opened) || Time.unscaledTime - _opened < RunesHeldSeconds;
            if (!still && _left.ClassListContains(StillClass)) {
                // A width set in the same frame would still take the old speed, none: move on the next call.
                _left.RemoveFromClassList(StillClass);
                return;
            }
            if (!still || !_seenAny) {
                _seenAny = true;
                LastSeen.Clear();
                LastSeen.AddRange(source.Children().Select(r => r.name));
            }
            if (!LastSeen.SequenceEqual(_shownRunes)) SetRunes(LastSeen, still);
        }

        /// <summary>Another game is entered: the last one's symbols are not this one's.</summary>
        public static void ForgetRunes() => _seenAny = false;

        private void SetRunes(List<string> running, bool still) {
            foreach (VisualElement old in _runes.Children().ToList()) {
                if (old.userData != null || running.Contains(old.name)) continue;
                old.userData = "gone";
                old.AddToClassList("enhanced-compass__rune--away");
                old.schedule.Execute(old.RemoveFromHierarchy).StartingIn(QuickMs);
            }
            int at = 0;
            foreach (string name in running) {
                VisualElement have = _runes.Children().FirstOrDefault(c => c.name == name && c.userData == null);
                if (have != null) {
                    at = _runes.IndexOf(have) + 1;
                    continue;
                }
                VisualElement rune = Box("enhanced-compass__rune", null);
                rune.name = name;
                VisualElement glow = Box("enhanced-compass__glow", rune);
                glow.style.backgroundImage = EnhancedArt.Load("glow");
                Box("enhanced-compass__symbol", rune).style.backgroundImage = RuneArt[name];
                _runes.Insert(at++, rune);
                if (still) {
                    glow.AddToClassList("enhanced-compass__glow--out");
                    continue;
                }
                rune.AddToClassList("enhanced-compass__rune--away");
                // Once it has been laid out small, or there is nothing to grow from.
                rune.schedule.Execute(() => {
                    rune.RemoveFromClassList("enhanced-compass__rune--away");
                    glow.AddToClassList("enhanced-compass__glow--out");
                }).StartingIn(50);
            }
            _shownRunes.Clear();
            _shownRunes.AddRange(running);
            if (running.Count > 0) _left.visible = true;
            else _left.schedule.Execute(() => { if (_shownRunes.Count == 0) _left.visible = false; }).StartingIn(QuickMs);
            _left.style.width = running.Count == 0 ? 0f : running.Count * RuneWidth + Padding(_left);
        }

        /// <summary>The width one symbol takes; the theme's <c>.enhanced-compass__rune</c>.</summary>
        private const float RuneWidth = 46f;

        /// <summary>Sizes the text and, on a narrow window, the whole piece: the same whatever it shows, so
        /// neither a spell nor a town rescales it.</summary>
        /// <param name="left">Free width from the window's middle to the portraits.</param>
        /// <param name="right">And to the buttons.</param>
        public void Fit(float fontSize, float left, float right) {
            _time.style.fontSize = fontSize;
            float half = Root.resolvedStyle.width * 0.5f;
            float needLeft = half + GameData.Resources.Spells.SpellPaletteEvents.Count * RuneWidth + Padding(_left);
            float needRight = half + (7.6f + PlaceRoomEm) * fontSize + Padding(_right);
            float scale = Mathf.Min(1f, left / needLeft, right / needRight);
            if (!(scale > 0f)) return;
            Root.style.scale = new Scale(new Vector2(scale, scale));
            _roomRight = right / scale - half;
        }

        public void Dispose() => Root.RemoveFromHierarchy();

        private static float Padding(VisualElement scroll) => scroll[0].resolvedStyle.paddingLeft + scroll[0].resolvedStyle.paddingRight;

        private static float Measure(Label label, string text) =>
            label.MeasureTextSize(text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;

        private static VisualElement Box(string cls, VisualElement parent) {
            VisualElement e = MovedElements.Box(cls);
            parent?.Add(e);
            return e;
        }

        private static Label Text(string name, VisualElement parent) {
            var l = new Label { name = name, pickingMode = PickingMode.Ignore };
            l.AddToClassList("enhanced-compass__label");
            // Named outright: left to the panel's default, the first layout was sometimes measured and drawn
            // in Unity's own sans, and stayed so until the text changed (seen live 2026-12-12).
            if (GameFonts.Game != null) l.style.unityFontDefinition = FontDefinition.FromSDFFont(GameFonts.Game);
            parent.Add(l);
            return l;
        }

        /// <summary>A scroll: the parchment, which clips what it has not unrolled to yet, and its rod.</summary>
        private VisualElement Scroll(string name, string cls) {
            VisualElement scroll = Box("enhanced-compass__scroll", Root);
            scroll.name = name;
            scroll.AddToClassList(cls);
            Box("enhanced-compass__paper", scroll).style.backgroundImage = EnhancedArt.Load("compass-scroll");
            Box("enhanced-compass__rod", scroll).style.backgroundImage = EnhancedArt.Load("compass-rod");
            return scroll;
        }

        private void DrawTicks(MeshGenerationContext mgc) {
            Rect r = mgc.visualElement.contentRect;
            if (float.IsNaN(_bearing)) return;
            for (int i = 0; i < Directions.Length * TickDegrees.Length; i++) {
                float d = i / TickDegrees.Length * 45f + TickDegrees[i % TickDegrees.Length];
                if (!Project(d, r.width * 0.5f, out float x, out float facing, out float light)) continue;
                var c = new Vector2(r.center.x + x, r.center.y);
                Polygon(mgc.painter2D, new Color(Steel.r, Steel.g, Steel.b, light * 0.8f), false,
                    c + new Vector2(0, -5), c + new Vector2(4 * facing, 0), c + new Vector2(0, 5), c + new Vector2(-4 * facing, 0));
            }
        }

        private static void DrawPointer(MeshGenerationContext mgc) {
            Rect r = mgc.visualElement.contentRect;
            Polygon(mgc.painter2D, Copper, true, r.min, new Vector2(r.xMax, r.yMin), new Vector2(r.center.x, r.yMax));
        }

        private static void Polygon(Painter2D p, Color fill, bool outlined, params Vector2[] points) {
            p.fillColor = fill;
            p.strokeColor = new Color32(26, 12, 4, 255);
            p.lineWidth = 1.5f;
            p.BeginPath();
            p.MoveTo(points[0]);
            foreach (Vector2 v in points.Skip(1)) p.LineTo(v);
            p.ClosePath();
            p.Fill();
            if (outlined) p.Stroke();
        }
    }
}
