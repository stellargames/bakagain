namespace BakAgain.ResourceManagement.Converters {
    using System.Collections.Generic;
    using BakAgain.Core;
    using UnityEngine;

    /// <summary>
    /// The original's round stone buttons (BICONS' 33 x 28 discs) cut to a clean circle with a lit and
    /// shaded rim, for Enhanced screens (TASK-1278). The picture on the stone keeps its own pixels. Made
    /// at run time from the player's game data, so no original art is shipped.
    /// </summary>
    public static class StoneRim {
        private const int Width = 165, Height = 168, CellsX = 33, CellsY = 28, Scale = 2;
        private const float Radius = 80f;        // inside the art's stair steps, which reach 82.5 x 84
        private const float Face = 74f;          // outside this the art has gaps and black shadow pixels
        private const float Band = 13f, Outline = 2.5f;

        // Keyed by what the picture shows, not by the sprite: Addressables makes a new sprite of the same
        // art per load, and other elements may still show the stone cut from an earlier one.
        private static readonly Dictionary<Hash128, Sprite> Cut = new();

        /// <summary>The sprite to draw: the cut stone in Enhanced when this is one of the original's discs
        /// (a mod's sharper stone has its own edge), else <paramref name="sprite"/> itself.</summary>
        public static Sprite For(Sprite sprite) {
            if (!GameOptions.Enhanced || sprite == null || sprite.texture.width != Width
                    || sprite.texture.height != Height || !sprite.texture.isReadable) {
                return sprite;
            }
            Color32[] art = sprite.texture.GetPixels32();
            if (!IsDisc(art)) return sprite;
            var key = new Hash128();
            key.Append(art);
            // == null is also true for one destroyed with the Play session that made it.
            if (!Cut.TryGetValue(key, out Sprite cut) || cut == null) {
                Cut[key] = cut = SpriteUnityConverter.CreateSprite(Draw(art), displayWidth: Width);
            }
            return cut;
        }

        private static bool IsDisc(Color32[] art) {
            int right = Width - 1, top = (Height - 1) * Width, middle = Height / 2 * Width;
            return art[0].a == 0 && art[right].a == 0 && art[top].a == 0 && art[top + right].a == 0
                && art[middle].a != 0 && art[middle + right].a != 0 && art[Width / 2].a != 0 && art[top + Width / 2].a != 0;
        }

        private static Texture2D Draw(Color32[] art) {
            Color[] soft = SoftCells(art);
            var to = new Color[Width * Scale * Height * Scale];
            for (int i = 0; i < to.Length; i++) {
                float x = (i % (Width * Scale) + 0.5f) / Scale, y = (i / (Width * Scale) + 0.5f) / Scale;
                float dx = x - Width * 0.5f, dy = y - Height * 0.5f;
                float r = Mathf.Sqrt(dx * dx + dy * dy), depth = Radius - r;
                // The rim's own stone is blurred: single pixels on a bevel read as dirt.
                float rim = Mathf.SmoothStep(0f, 1f, 1f - depth / Band);
                Color c = Color.Lerp(At(art, dx, dy, r), Soft(soft, x, y), rim);
                float facing = (dy * 0.835f - dx * 0.55f) / Mathf.Max(r, 1f);   // light from the upper left; y is up
                float light = 1f + rim * facing * (facing > 0f ? 0.55f : 0.62f);
                light *= 1f - 0.55f * Mathf.Clamp01(1f - depth / Outline);
                float groove = (depth - Band) / 2.5f;
                light *= 1f - 0.16f * Mathf.Exp(-groove * groove);
                c *= light;
                c.a = Mathf.Clamp01(depth * Scale + 0.5f);
                to[i] = c;
            }
            var stone = new Texture2D(Width * Scale, Height * Scale, TextureFormat.RGBA32, mipChain: true) {
                name = nameof(StoneRim), wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear,
            };
            stone.SetPixels(to);
            stone.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return stone;
        }

        /// <summary>The art at an offset from its middle; past <see cref="Face"/>, the last stone before it.</summary>
        private static Color At(Color32[] art, float dx, float dy, float r) {
            float f = r > Face ? Face / r : 1f;
            return art[(int)(Height * 0.5f + dy * f) * Width + (int)(Width * 0.5f + dx * f)];
        }

        /// <summary>One colour per original pixel, blurred by about one of them.</summary>
        private static Color[] SoftCells(Color32[] art) {
            var cells = new Color[CellsX * CellsY];
            for (int i = 0; i < cells.Length; i++) {
                float dx = (i % CellsX + 0.5f) * Width / CellsX - Width * 0.5f, dy = (i / CellsX + 0.5f) * Height / CellsY - Height * 0.5f;
                cells[i] = At(art, dx, dy, Mathf.Sqrt(dx * dx + dy * dy));
            }
            var across = new Color[cells.Length];
            var both = new Color[cells.Length];
            int[] weights = { 1, 4, 6, 4, 1 };
            for (int i = 0; i < cells.Length; i++)
                for (int k = -2; k <= 2; k++) across[i] += cells[i / CellsX * CellsX + Mathf.Clamp(i % CellsX + k, 0, CellsX - 1)] * (weights[k + 2] / 16f);
            for (int i = 0; i < cells.Length; i++)
                for (int k = -2; k <= 2; k++) both[i] += across[Mathf.Clamp(i / CellsX + k, 0, CellsY - 1) * CellsX + i % CellsX] * (weights[k + 2] / 16f);
            return both;
        }

        private static Color Soft(Color[] cells, float x, float y) {
            float u = Mathf.Clamp(x * CellsX / Width - 0.5f, 0f, CellsX - 1.001f), v = Mathf.Clamp(y * CellsY / Height - 0.5f, 0f, CellsY - 1.001f);
            int at = (int)v * CellsX + (int)u;
            return Color.Lerp(Color.Lerp(cells[at], cells[at + 1], u % 1f), Color.Lerp(cells[at + CellsX], cells[at + CellsX + 1], u % 1f), v % 1f);
        }
    }
}
