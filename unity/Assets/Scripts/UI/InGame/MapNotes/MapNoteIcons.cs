namespace BakAgain.UI.InGame.MapNotes {
    using System.Collections.Generic;
    using GameData.Resources.GameState;
    using UnityEngine;

    /// <summary>
    /// The six map-note icons (TASK-873), drawn once at runtime: a coloured stone badge with a pale glyph,
    /// antialiased from distance functions, so they are sharp at any map size and ship no image files.
    /// </summary>
    public static class MapNoteIcons {
        private const int Size = 128;
        private static readonly Dictionary<MapNoteIcon, Texture2D> Textures = new();
        private static readonly Dictionary<MapNoteIcon, Sprite> Sprites = new();

        public static Texture2D Texture(MapNoteIcon icon) {
            if (!Textures.TryGetValue(icon, out Texture2D t) || t == null) {
                t = Draw(icon);
                Textures[icon] = t;
            }
            return t;
        }

        public static Sprite Sprite(MapNoteIcon icon) {
            if (!Sprites.TryGetValue(icon, out Sprite s) || s == null) {
                s = UnityEngine.Sprite.Create(Texture(icon), new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f));
                Sprites[icon] = s;
            }
            return s;
        }

        // FULLMAP.PAL's own pens nearest the hues these had (TASK-1276): 14, 58, 239, 119, 39, 205.
        private static Color Badge(MapNoteIcon icon) => icon switch {
            MapNoteIcon.Chest => new Color32(154, 109, 56, 255),
            MapNoteIcon.Danger => new Color32(142, 56, 32, 255),
            MapNoteIcon.Quest => new Color32(65, 97, 174, 255),
            MapNoteIcon.Shop => new Color32(73, 105, 65, 255),
            MapNoteIcon.Camp => new Color32(174, 89, 48, 255),
            _ => new Color32(105, 105, 121, 255),
        };

        private static Texture2D Draw(MapNoteIcon icon) {
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, mipChain: true) {
                name = "MapNote" + icon, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp,
            };
            var px = new Color[Size * Size];
            Color badge = Badge(icon), rim = new(0.12f, 0.10f, 0.08f), glyph = new(0.98f, 0.94f, 0.84f);
            float aa = 1.5f / Size;
            for (int y = 0; y < Size; y++) {
                for (int x = 0; x < Size; x++) {
                    // -1..1, y up.
                    var p = new Vector2((x + 0.5f) / Size * 2f - 1f, (y + 0.5f) / Size * 2f - 1f);
                    float disc = p.magnitude - 0.92f;
                    float inner = p.magnitude - 0.80f;
                    Color c = Color.Lerp(rim, badge, Mathf.Clamp01(0.5f - inner / aa));
                    c = Color.Lerp(c, glyph, Mathf.Clamp01(0.5f - Glyph(icon, p) / aa));
                    c.a = Mathf.Clamp01(0.5f - disc / aa);
                    px[y * Size + x] = c;
                }
            }
            tex.SetPixels(px);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        // Signed distance to the glyph (negative inside), in the same -1..1 units.
        private static float Glyph(MapNoteIcon icon, Vector2 p) {
            switch (icon) {
                case MapNoteIcon.Chest: {
                    float body = Box(p - new Vector2(0, -0.12f), new Vector2(0.46f, 0.26f));
                    float lid = Box(p - new Vector2(0, 0.24f), new Vector2(0.46f, 0.08f));
                    float gap = Box(p - new Vector2(0, 0.10f), new Vector2(0.5f, 0.035f));
                    return Mathf.Max(Mathf.Min(body, lid), -gap);
                }
                case MapNoteIcon.Danger: {
                    float bar = Box(p - new Vector2(0, 0.14f), new Vector2(0.09f, 0.34f));
                    float dot = (p - new Vector2(0, -0.40f)).magnitude - 0.11f;
                    return Mathf.Min(bar, dot);
                }
                case MapNoteIcon.Quest:
                    return Star(p, 0.56f, 0.24f);
                case MapNoteIcon.Shop: {
                    float coin = Mathf.Abs(p.magnitude - 0.40f) - 0.09f;
                    float mark = Box(p, new Vector2(0.06f, 0.20f));
                    return Mathf.Min(coin, mark);
                }
                case MapNoteIcon.Camp: {
                    // A tent: a triangle with its door cut out.
                    float tri = Triangle(p, new Vector2(-0.52f, -0.40f), new Vector2(0.52f, -0.40f), new Vector2(0, 0.46f));
                    float door = Triangle(p, new Vector2(-0.16f, -0.41f), new Vector2(0.16f, -0.41f), new Vector2(0, 0.02f));
                    return Mathf.Max(tri, -door);
                }
                default:
                    return p.magnitude - 0.26f;
            }
        }

        private static float Box(Vector2 p, Vector2 half) {
            Vector2 d = new(Mathf.Abs(p.x) - half.x, Mathf.Abs(p.y) - half.y);
            return new Vector2(Mathf.Max(d.x, 0), Mathf.Max(d.y, 0)).magnitude + Mathf.Min(Mathf.Max(d.x, d.y), 0);
        }

        private static float Triangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c) {
            float Edge(Vector2 u, Vector2 v) {
                Vector2 e = v - u, n = new Vector2(e.y, -e.x).normalized;
                return Vector2.Dot(p - u, n);
            }
            // Counter-clockwise a, b, c: outward normals point right of each edge.
            return Mathf.Max(Edge(a, b), Mathf.Max(Edge(b, c), Edge(c, a)));
        }

        private static float Star(Vector2 p, float outer, float inner) {
            float best = float.MaxValue;
            bool inside = false;
            var pts = new Vector2[10];
            for (int i = 0; i < 10; i++) {
                float r = i % 2 == 0 ? outer : inner, a = Mathf.PI / 2 + i * Mathf.PI / 5;
                pts[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            }
            for (int i = 0, j = 9; i < 10; j = i++) {
                Vector2 a = pts[j], b = pts[i], e = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, e) / e.sqrMagnitude);
                best = Mathf.Min(best, (p - a - e * t).magnitude);
                if ((a.y > p.y) != (b.y > p.y) && p.x < a.x + (p.y - a.y) / (b.y - a.y) * e.x) {
                    inside = !inside;
                }
            }
            return inside ? -best : best;
        }
    }
}
