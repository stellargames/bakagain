namespace BakAgain.UI.InGame {
    using BakAgain.Core;
    using GameData;
    using GameData.Resources.Character;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// Enhanced HUD (spec 2026-10-08 §3): a stamina-then-health arc behind a moved portrait, and one
    /// dot on its rim per active condition. Values from the same reader the camp table uses.
    /// </summary>
    public sealed class PortraitRingView {
        private static readonly Color StaminaColour = new Color32(212, 160, 42, 255);
        private static readonly Color HealthColour = new Color32(184, 50, 42, 255);
        private static readonly Color EmptyColour = new Color(0, 0, 0, 0.5f);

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
            _dots = new VisualElement { pickingMode = PickingMode.Ignore };
            _dots.AddToClassList("enhanced-hud__ring");
            head.Insert(0, _ring);
            head.Add(_dots);
        }

        public void Remove() { _ring.RemoveFromHierarchy(); _dots.RemoveFromHierarchy(); }

        public void Refresh() {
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
                dot.AddToClassList($"enhanced-hud__dot--{(ActorCondition)c}");
                // On the rim, clockwise from the bottom: proportions of the portrait's own box.
                float a = Mathf.PI * (0.5f + 0.18f * i++);
                dot.style.left = Length.Percent(50 + 46 * Mathf.Cos(a) - 9);
                dot.style.top = Length.Percent(50 + 46 * Mathf.Sin(a) - 9);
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
            p.lineWidth = radius * 0.12f;
            Arc(p, c, radius, 0, 1, EmptyColour);
            Arc(p, c, radius, 0, (float)fractions.S, StaminaColour);
            Arc(p, c, radius, (float)fractions.S, (float)(fractions.S + fractions.H), HealthColour);
            // A soft dark edge where the face meets the ring, so the face sits inside it (TASK-1259).
            float ring = p.lineWidth;
            p.lineWidth = radius * 0.06f;
            p.strokeColor = InnerShadowColour;
            p.BeginPath();
            p.Arc(c, radius - ring - p.lineWidth / 2, Angle.Degrees(0), Angle.Degrees(360));
            p.Stroke();
        }

        private static readonly Color InnerShadowColour = new(0f, 0f, 0f, 0.4f);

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
            head.Insert(0, ring);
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
            p.Arc(c, radius - p.lineWidth / 2, Angle.Degrees(-90 + 360 * from), Angle.Degrees(-90 + 360 * to));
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
