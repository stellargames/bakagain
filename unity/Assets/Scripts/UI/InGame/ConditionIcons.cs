namespace BakAgain.UI.InGame {
    using System.Collections.Generic;
    using BakAgain.Core;
    using GameData;
    using UnityEngine;
    using UnityEngine.AddressableAssets;
    using UnityEngine.ResourceManagement.AsyncOperations;
    using UnityEngine.UIElements;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    /// <summary>
    /// The Enhanced portraits' condition icons (TASK-1279): one of the game's own pictures on the game's
    /// blank button stone, inside a ring of the condition's colour. Drawn once at run time from the art in
    /// use (the player's game data or an art mod), so no original art is shipped.
    /// </summary>
    public static class ConditionIcons {
        private const int Size = 168;                       // the radii below are in these pixels
        private const float Disc = 82f, Ring = 77f, Face = 65f;
        private const string Stone = "BICONS1.BMX#25";      // the blank button
        private static readonly Color Edge = new Color32(12, 8, 5, 255), Bone = new Color32(214, 196, 160, 255);

        private static readonly ILogger Logger = LogManager.LoggerFactory.CreateLogger(nameof(ConditionIcons));
        private static readonly Dictionary<ActorCondition, Texture2D> Drawn = new();

        /// <summary>Shows the icon on <paramref name="element"/>, as soon as its art is loaded.</summary>
        public static void Show(VisualElement element, ActorCondition condition) {
            // == null is also true for one destroyed with the Play session that made it.
            if (Drawn.TryGetValue(condition, out Texture2D icon) && icon != null) {
                element.style.backgroundImage = icon;
                return;
            }
            string art = Art(condition);
            // One icon shows two pictures; the last to arrive draws it. The cross has only the stone.
            AsyncOperationHandle<Sprite> stone = Addressables.LoadAssetAsync<Sprite>(Stone);
            AsyncOperationHandle<Sprite> picture = art == null ? default : Addressables.LoadAssetAsync<Sprite>(art);
            int waiting = art == null ? 1 : 2;
            void Arrived(AsyncOperationHandle<Sprite> _) {
                if (--waiting > 0) return;
                Sprite s = Result(stone), p = art == null ? null : Result(picture);
                if (s != null && (art == null || p != null)) {
                    // Another portrait may have drawn it while these were loading.
                    if (!Drawn.TryGetValue(condition, out Texture2D made) || made == null) {
                        Drawn[condition] = made = Draw(condition, s.texture, p != null ? p.texture : null);
                    }
                    element.style.backgroundImage = made;
                } else {
                    Logger.LogError("No icon for {Condition}: '{Stone}' or '{Art}' did not load", condition, Stone, art);
                }
                if (stone.IsValid()) Addressables.Release(stone);
                if (art != null && picture.IsValid()) Addressables.Release(picture);
            }
            stone.Completed += Arrived;
            if (art != null) picture.Completed += Arrived;
        }

        private static Sprite Result(AsyncOperationHandle<Sprite> h) =>
            h.IsValid() && h.Status == AsyncOperationStatus.Succeeded ? h.Result : null;

        private static string Art(ActorCondition condition) => condition switch {
            ActorCondition.Sick or ActorCondition.Healing => "BICONS1.BMX#18",   // the heart button
            ActorCondition.Poisoned => "INVSHP1.BMX#39",                         // the Poisoned Quarrels' drop
            ActorCondition.Drunk => "INVSHP1.BMX#79",                            // Ale Cask
            ActorCondition.Starving => "INVSHP1.BMX#72",                         // Rations
            ActorCondition.NearDeath => "INVSHP1.BMX#66",                        // the Interdictor Key's skull
            _ => null,                                                           // Plagued: our own black cross
        };

        // OPTIONS.PAL pens 128, 180, 224, 132, 9, 174, 110: the colours the dots had (TASK-1276).
        private static Color Colour(ActorCondition condition) => condition switch {
            ActorCondition.Sick => new Color32(207, 199, 105, 255),
            ActorCondition.Plagued => new Color32(121, 97, 142, 255),
            ActorCondition.Poisoned => new Color32(52, 130, 69, 255),
            ActorCondition.Drunk => new Color32(190, 117, 52, 255),
            ActorCondition.Healing => new Color32(73, 130, 182, 255),
            ActorCondition.Starving => new Color32(166, 158, 150, 255),
            _ => new Color32(190, 4, 0, 255),
        };

        /// <summary>Whether a pixel of the source picture belongs to the icon; u, v run 0..1 from the upper left.</summary>
        private static bool Wanted(ActorCondition condition, float u, float v, Color c) => condition switch {
            // Only the red of the heart, not the stone it is painted on.
            ActorCondition.Sick or ActorCondition.Healing =>
                Mathf.Abs(u - 0.5f) < 0.36f && Mathf.Abs(v - 0.52f) < 0.36f && c.r > 0.18f && c.r > 2.6f * c.g,
            // Only the drop; the arrow's tip reaches into its upper left corner.
            ActorCondition.Poisoned => u > 0.828f && v > 0.255f && v < 0.57f && !(u < 0.87f && v < 0.31f),
            ActorCondition.NearDeath => u < 0.45f,
            _ => true,
        };

        internal static Texture2D Draw(ActorCondition condition, Texture2D stone, Texture2D art) {
            bool cross = condition == ActorCondition.Plagued;
            Picture p = cross ? Cross(stone.width > 165 ? 120 : 15) : Cut(condition, art);   // blocky beside the original's art
            float scale = cross ? 102f / p.W
                : Mathf.Min(132f / Mathf.Sqrt(p.W * p.W + p.H * p.H), 107f / Mathf.Max(p.W, p.H));
            var shown = new Color[Size * Size];
            for (int i = 0; i < shown.Length; i++) {
                float x = (i % Size - Size * 0.5f) / scale + p.W * 0.5f, y = (i / Size - Size * 0.5f) / scale + p.H * 0.5f;
                shown[i] = p.Average(x, y, 1f / scale);
            }
            var ground = new Picture { W = stone.width, H = stone.height, Px = Premultiplied(stone.GetPixels()) };
            Color ring = Colour(condition), edge = cross ? Bone : Edge;
            int reach = cross ? 4 : 3;
            var to = new Color[Size * Size];
            for (int i = 0; i < to.Length; i++) {
                int x = i % Size, y = i / Size;
                float r = new Vector2(x + 0.5f - Size * 0.5f, y + 0.5f - Size * 0.5f).magnitude;
                if (r > Disc + 1f) continue;
                // The button's own stepped border stays under the ring.
                Color c = ground.Average(Inset(x, ground.W), Inset(y, ground.H), 0.88f * ground.W / Size);
                c = Color.Lerp(c, new Color(0.08f, 0.055f, 0.03f), 0.35f);
                float outline = 0f;
                for (int dy = -reach; dy <= reach; dy++)
                    for (int dx = -reach; dx <= reach; dx++) {
                        int at = i + dy * Size + dx;
                        if (dx * dx + dy * dy <= reach * reach + 1 && at >= 0 && at < shown.Length) outline = Mathf.Max(outline, shown[at].a);
                    }
                c = Color.Lerp(c, edge, outline);
                c = shown[i] + c * (1f - shown[i].a);
                c = Color.Lerp(c, ring, Mathf.Clamp01(r - Face + 0.5f));
                c = Color.Lerp(c, Edge, Mathf.Clamp01(r - Ring + 0.5f));
                c.a = Mathf.Clamp01(Disc - r + 0.5f);
                to[i] = c;
            }
            var icon = new Texture2D(Size, Size, TextureFormat.RGBA32, mipChain: true) {
                name = "Condition" + condition, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp,
            };
            icon.SetPixels(to);
            icon.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            return icon;
        }

        private static float Inset(int at, int size) => size * (0.06f + 0.88f * at / Size);

        /// <summary>The wanted part of the art, trimmed, in its final colours and the right way up.</summary>
        private static Picture Cut(ActorCondition condition, Texture2D art) {
            int w = art.width, h = art.height, x0 = w, x1 = -1, y0 = h, y1 = -1;
            Color[] px = art.GetPixels();
            float brightest = 0.01f;
            for (int i = 0; i < px.Length; i++) {
                int x = i % w, y = i / w;
                if (px[i].a < 0.25f || !Wanted(condition, (x + 0.5f) / w, 1f - (y + 0.5f) / h, px[i])) { px[i] = default; continue; }
                x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y);
                brightest = Mathf.Max(brightest, px[i].r);
            }
            if (x1 < 0) return new Picture { W = 1, H = 1, Px = new Color[1] };   // a mod's art with nothing there: a bare stone
            if (condition == ActorCondition.Sick) {   // the same heart, gone sallow
                for (int i = 0; i < px.Length; i++) {
                    float light = px[i].r / brightest;
                    px[i] = new Color(0.77f * light, 0.745f * light, 0.33f * light, px[i].a);
                }
            }
            px = Premultiplied(px);
            int cw = x1 - x0 + 1, ch = y1 - y0 + 1;
            bool turn = condition == ActorCondition.NearDeath;   // the skull lies on its side on the key
            var cut = new Picture { W = turn ? ch : cw, H = turn ? cw : ch };
            cut.Px = new Color[cw * ch];
            for (int y = 0; y < cut.H; y++)
                for (int x = 0; x < cut.W; x++)
                    cut.Px[y * cut.W + x] = turn ? px[(y0 + x) * w + x1 - y] : px[(y0 + y) * w + x0 + x];
            return cut;
        }

        /// <summary>A black cross with a faint light along its upper left.</summary>
        private static Picture Cross(int n) {
            var p = new Picture { W = n, H = n, Px = new Color[n * n] };
            for (int i = 0; i < p.Px.Length; i++) {
                float x = (i % n + 0.5f) * 15f / n, y = 15f - (i / n + 0.5f) * 15f / n;   // 15 units across, y down
                bool upright = x > 5f && x < 10f, bar = y > 5f && y < 10f;
                if (!upright && !bar) continue;
                float across = upright && bar ? Mathf.Min(x, y) : upright ? x : y;
                float light = Mathf.Max(0f, 1f - Mathf.Abs(across - 6.5f));
                p.Px[i] = Color.Lerp(new Color32(22, 18, 24, 255), new Color32(64, 54, 70, 255), light);
            }
            return p;
        }

        private static Color[] Premultiplied(Color[] px) {
            for (int i = 0; i < px.Length; i++) px[i] = new Color(px[i].r * px[i].a, px[i].g * px[i].a, px[i].b * px[i].a, px[i].a);
            return px;
        }

        private struct Picture {
            public int W, H;
            public Color[] Px;   // premultiplied, bottom row first as Unity keeps them

            /// <summary>The mean of the square of side <paramref name="size"/> from x, y; outside counts as clear.</summary>
            public Color Average(float x, float y, float size) {
                int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
                int x1 = Mathf.Max(x0 + 1, Mathf.FloorToInt(x + size)), y1 = Mathf.Max(y0 + 1, Mathf.FloorToInt(y + size));
                Color sum = default;
                for (int j = Mathf.Max(0, y0); j < Mathf.Min(H, y1); j++)
                    for (int i = Mathf.Max(0, x0); i < Mathf.Min(W, x1); i++) sum += Px[j * W + i];
                return sum / ((x1 - x0) * (y1 - y0));
            }
        }
    }
}
