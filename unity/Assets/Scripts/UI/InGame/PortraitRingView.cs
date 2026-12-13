namespace BakAgain.UI.InGame {
    using BakAgain.Core;
    using GameData;
    using GameData.Resources.Character;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// Enhanced HUD (spec 2026-10-08 §3): a stamina-then-health arc behind a moved portrait, and one
    /// icon on its rim per active condition (<see cref="ConditionIcons"/>). Values from the same reader the camp table uses.
    /// </summary>
    public sealed class PortraitRingView {
        private static readonly Color StaminaColour = new Color32(203, 146, 52, 255);   // OPTIONS.PAL pen 99 (TASK-1276)
        private static readonly Color HealthColour = new Color32(162, 52, 40, 255);     // OPTIONS.PAL pen 41

        private readonly GameSession _session;
        private readonly int _slot;
        private readonly VisualElement _ring;
        private readonly VisualElement _dots;
        private (double S, double H) _fractions;
        private int _conditionMask = -1;

        public PortraitRingView(GameSession session, VisualElement head, int slot) {
            _session = session;
            _slot = slot;
            _ring = new VisualElement { pickingMode = PickingMode.Ignore };
            _ring.AddToClassList("enhanced-hud__ring");
            _ring.generateVisualContent += Draw;
            _dots = new VisualElement { name = DotsName, pickingMode = PickingMode.Ignore };
            _dots.AddToClassList("enhanced-hud__ring");
            // Over the face, not under it: the bezel covers the face art's stepped round border.
            head.Add(_ring);
            head.Q(BandName)?.BringToFront();
            head.Add(_dots);
        }

        private const string BandName = "portrait_band", DotsName = "portrait_dots";

        /// <summary>The member a screen is showing: the original's steel blue ring (HEADS.BMX #7).</summary>
        public const string ActiveBand = "enhanced-portrait-band--active";
        /// <summary>Who a drop goes to: the original's red (#8-11), while the item is held over the portrait
        /// and while it flies in. Two classes, as either can end first.</summary>
        public const string ReceiverBand = "enhanced-portrait-band--receiver";
        public const string FlightBand = "enhanced-portrait-band--flight";

        /// <summary>
        /// Marks a portrait, or takes the mark away: a slim band over the edge between the face and the
        /// health ring, in the colour of the original's ring (owner, 2026-12-13). One look for the
        /// inventory, the loot, the shop and the cast screen.
        /// </summary>
        public static void SetBand(VisualElement head, string kind, bool on) {
            VisualElement band = head?.Q(BandName);
            if (head == null || (band == null && !on)) return;
            if (band == null) {
                band = new VisualElement { name = BandName, pickingMode = PickingMode.Ignore };
                band.AddToClassList("enhanced-portrait-band");
                head.Add(band);
            }
            band.EnableInClassList(kind, on);
            band.BringToFront();   // over a face added since, and under the condition icons
            head.Q(DotsName)?.BringToFront();
        }

        /// <summary>For a screen giving its portraits back to the original layout.</summary>
        public static void RemoveBand(VisualElement head) => head?.Q(BandName)?.RemoveFromHierarchy();

        public void Remove() { _ring.RemoveFromHierarchy(); _dots.RemoveFromHierarchy(); }

        public void Refresh() {
            // A screen may add the face as a child after the ring (the inventory's partyhead_N), which
            // drew the face's stepped border over the ring: keep the ring and dots on top.
            VisualElement head = _dots.parent;
            if (head != null && head.IndexOf(_dots) != head.childCount - 1) {
                _ring.BringToFront();
                head.Q(BandName)?.BringToFront();
                _dots.BringToFront();
            }
            byte[] roster = _session.ActivePartyIndices;
            bool present = _slot < roster.Length;
            _ring.visible = _dots.visible = present;
            if (!present) return;
            int id = roster[_slot];
            (double S, double H) f = PortraitRing.Fractions(
                // Peek, not EffectiveStat: the faithful HUD makes no such read, and EffectiveStat
                // writes the cached-effective byte the save carries.
                _session.PeekEffectiveStat(id, ActorAttribute.Stamina),
                _session.PeekEffectiveStat(id, ActorAttribute.Health),
                _session.EffectivePoolMax(id));
            if (f != _fractions) { _fractions = f; _ring.MarkDirtyRepaint(); }
            RebuildDots(_session.ConditionsOf(id));
        }

        private void RebuildDots(ActorConditions conditions) {
            int mask = 0;
            for (int c = 0; c < ActorConditions.Count; c++) {
                if (conditions != null && conditions.Has((ActorCondition)c)) mask |= 1 << c;
            }
            if (mask == _conditionMask) return;
            _conditionMask = mask;
            _dots.Clear();
            int i = 0;
            for (int c = 0; c < ActorConditions.Count; c++) {
                if ((mask & (1 << c)) == 0) continue;
                var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                dot.AddToClassList("enhanced-hud__dot");
                ConditionIcons.Show(dot, (ActorCondition)c);
                // On the rim, clockwise from the bottom: proportions of the portrait's own box.
                float a = Mathf.PI * (0.5f + 0.19f * i++);
                dot.style.left = Length.Percent(50 + 46 * Mathf.Cos(a) - 12);   // 12: half the theme's 24% size
                dot.style.top = Length.Percent(50 + 46 * Mathf.Sin(a) - 12);
                _dots.Add(dot);
            }
        }

        private void Draw(MeshGenerationContext ctx) => DrawRing(ctx, _ring.contentRect, _fractions);

        /// <summary>The stamina-then-health arc in <paramref name="r"/>; shared with the combat coins.</summary>
        internal static void DrawRing(MeshGenerationContext ctx, Rect r, (double S, double H) fractions) {
            Vector2 c = r.center;
            float radius = Mathf.Min(r.width, r.height) * 0.5f;
            if (radius <= 0f) return;
            Painter2D p = ctx.painter2D;
            // One rounded band: the track (the ring's USS colour: dark, dark red on the combat medallion
            // for a foe's turn), the stamina and health arcs across its full width, then shading that
            // darkens both edges, so it reads as rounded; no highlight (it looked plastic). It is
            // wide on purpose: its inner edge lies inside HEADS.BMX's own round border, whose
            // stair-steps it covers (owner, 2026-12-11).
            float w = radius * 0.17f;   // owner 2026-12-11: 0.24 was too thick
            float mid = radius - w / 2;
            Circle(p, c, mid, w, ctx.visualElement.resolvedStyle.color);
            p.lineWidth = w;
            Arc(p, c, mid, 0, (float)fractions.S, StaminaColour);
            Arc(p, c, mid, (float)fractions.S, (float)(fractions.S + fractions.H), HealthColour);
            const int steps = 8;
            float step = w * 0.4f / steps;
            for (int i = 0; i < steps; i++) {
                float t = 1f - (float)i / steps;
                var shade = new Color(0f, 0f, 0f, 0.7f * t * t);
                Circle(p, c, radius - (i + 0.5f) * step, step, shade);       // outer edge
                Circle(p, c, radius - w + (i + 0.5f) * step, step, shade);   // inner edge
            }
        }

        private static void Circle(Painter2D p, Vector2 c, float radius, float width, Color colour) {
            p.lineWidth = width;
            p.strokeColor = colour;
            p.BeginPath();
            p.Arc(c, radius, Angle.Degrees(0), Angle.Degrees(360));
            p.Stroke();
        }

        /// <summary>
        /// A free-standing ring for any head (the Enhanced combat HUD's party coins): the same arcs,
        /// fed directly, plus the coin's variant as a theme class (<c>enhanced-ring--active</c>,
        /// <c>--acted</c>, <c>--down</c>, <c>--summon</c>) and its badge.
        /// </summary>
        public static VisualElement Coin(VisualElement head) {
            var ring = new VisualElement { name = "coin-ring", pickingMode = PickingMode.Ignore };
            ring.AddToClassList("enhanced-hud__ring");
            ring.userData = (0d, 0d);
            ring.generateVisualContent += ctx => DrawRing(ctx, ring.contentRect, ((double, double))ring.userData);
            var badge = new VisualElement { name = "coin-badge", pickingMode = PickingMode.Ignore };
            badge.AddToClassList("enhanced-ring__badge");
            badge.userData = RingVariant.Ready;
            badge.generateVisualContent += ctx => DrawBadge(ctx, badge.contentRect, (RingVariant)badge.userData);
            head.Add(ring);   // over the face, as the travel ring
            head.Add(badge);
            return ring;
        }

        /// <summary>Sets a <see cref="Coin"/>'s fractions and variant.</summary>
        public static void SetCoin(VisualElement head, (double S, double H) fractions, RingVariant variant) {
            VisualElement ring = head.Q("coin-ring");
            if (ring != null && !ring.userData.Equals(fractions)) {
                ring.userData = fractions;
                ring.MarkDirtyRepaint();
            }
            foreach (RingVariant v in System.Enum.GetValues(typeof(RingVariant))) {
                head.EnableInClassList("enhanced-ring--" + v.ToString().ToLowerInvariant(), v == variant);
            }
            VisualElement badge = head.Q("coin-badge");
            if (badge != null && !variant.Equals(badge.userData)) {
                badge.userData = variant;
                badge.MarkDirtyRepaint();
            }
        }

        // The badge's glyph, drawn (no font has to carry it): a tick for acted. A downed member has no badge,
        // the portrait dims instead (owner, 2026-11-01).
        private static void DrawBadge(MeshGenerationContext ctx, Rect r, RingVariant variant) {
            if (variant != RingVariant.Acted || r.width <= 0f) return;
            Painter2D p = ctx.painter2D;
            p.lineWidth = Mathf.Max(1.5f, r.width * 0.16f);
            p.strokeColor = Color.white;
            p.lineCap = LineCap.Round;
            float m = r.width * 0.28f;
            p.BeginPath();
            p.MoveTo(new Vector2(r.xMin + m, r.center.y));
            p.LineTo(new Vector2(r.center.x - r.width * 0.05f, r.yMax - m));
            p.LineTo(new Vector2(r.xMax - m, r.yMin + m));
            p.Stroke();
        }

        private static void Arc(Painter2D p, Vector2 c, float radius, float from, float to, Color colour) {
            if (to <= from) return;
            p.strokeColor = colour;
            p.BeginPath();
            p.Arc(c, radius, Angle.Degrees(-90 + 360 * from), Angle.Degrees(-90 + 360 * to));
            p.Stroke();
        }
    }

    /// <summary>How a combat coin is drawn: whose turn it is, who has acted, who is down, a summon.</summary>
    public enum RingVariant { Ready, Active, Acted, Down, Summon }

    /// <summary>
    /// The rings on one screen's portraits, following the Health rings switch: the travel HUD, the
    /// inventory and the cast screen each hold one.
    /// </summary>
    public sealed class PortraitRingSet {
        private readonly GameSession _session;
        private readonly System.Func<int, VisualElement> _head;
        private readonly int _count;
        private PortraitRingView[] _rings;

        /// <param name="head">The portrait element of each slot; the ring is drawn round it.</param>
        public PortraitRingSet(GameSession session, int count, System.Func<int, VisualElement> head) {
            _session = session;
            _count = count;
            _head = head;
        }

        /// <summary>Adds or takes away the rings as the switch now says, then reads the party's stats.</summary>
        public void Refresh() {
            bool on = _session != null && GameOptions.IsOn(EnhancedFeature.PortraitRings);
            if (on && _rings == null) {
                _rings = new PortraitRingView[_count];
                for (int i = 0; i < _count; i++) {
                    VisualElement head = _head(i);
                    _rings[i] = head != null ? new PortraitRingView(_session, head, i) : null;
                }
            } else if (!on) {
                Remove();
            }
            if (_rings == null) return;
            foreach (PortraitRingView r in _rings) r?.Refresh();
        }

        public void Remove() {
            if (_rings == null) return;
            foreach (PortraitRingView r in _rings) r?.Remove();
            _rings = null;
        }
    }
}
