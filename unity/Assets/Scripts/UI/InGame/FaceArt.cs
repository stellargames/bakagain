namespace BakAgain.UI.InGame {
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>
    /// The portrait faces, smoothed for Enhanced (TASK-1259).
    /// </summary>
    /// <remarks>
    /// HEADS.BMX stores each face at 280x270 with every original pixel already a 5x6 block, so
    /// filtering that texture only softens the block edges. The smooth copy samples one texel per
    /// block (the face's own 56x45 grid) and interpolates between them at the stored size.
    /// Classic keeps the stored sprite.
    /// </remarks>
    public static class FaceArt {
        private static readonly Dictionary<Sprite, Sprite> Smoothed = new();

        /// <summary>The face to draw: the smooth copy when <paramref name="smooth"/>, else the stored one.</summary>
        public static Sprite For(Sprite face, bool smooth) {
            if (!smooth || face == null || face.texture == null || !face.texture.isReadable) {
                return face;
            }
            if (!Smoothed.TryGetValue(face, out Sprite s) || s == null) {
                Smoothed[face] = s = Build(face);
            }
            return s;
        }

        private static Sprite Build(Sprite face) {
            Texture2D src = face.texture;
            Color32[] px = src.GetPixels32();
            int w = src.width, h = src.height;
            (int bx, int by) = BlockSize(px, w, h);
            int gw = w / bx, gh = h / by;
            var grid = new Color32[gw * gh];
            for (int y = 0; y < gh; y++) {
                for (int x = 0; x < gw; x++) {
                    grid[y * gw + x] = px[(y * by + by / 2) * w + x * bx + bx / 2];
                }
            }
            // Back to the stored size, interpolating between block centres: the stored size is
            // also the face's aspect (the blocks are not square), and the HUD lays out by it.
            var outPx = new Color32[w * h];
            for (int y = 0; y < h; y++) {
                float fy = Mathf.Clamp((y + 0.5f) / by - 0.5f, 0, gh - 1);
                int y0 = (int)fy, y1 = Mathf.Min(y0 + 1, gh - 1);
                for (int x = 0; x < w; x++) {
                    float fx = Mathf.Clamp((x + 0.5f) / bx - 0.5f, 0, gw - 1);
                    int x0 = (int)fx, x1 = Mathf.Min(x0 + 1, gw - 1);
                    Color32 top = Color32.Lerp(grid[y0 * gw + x0], grid[y0 * gw + x1], fx - x0);
                    Color32 bottom = Color32.Lerp(grid[y1 * gw + x0], grid[y1 * gw + x1], fx - x0);
                    outPx[y * w + x] = Color32.Lerp(top, bottom, fy - y0);
                }
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) {
                name = src.name + " (smooth)", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            };
            tex.SetPixels32(outPx);
            tex.Apply();
            return Sprite.Create(tex, face.rect, face.pivot / face.rect.size, face.pixelsPerUnit, 0, SpriteMeshType.FullRect);
        }

        /// <summary>
        /// The block the art was blown up by: the greatest common divisor of every run of equal
        /// texels along rows (x) and columns (y). The stored faces divide exactly (280 = 56 x 5,
        /// 270 = 45 x 6). 1 for art drawn at its own size (an HD mod), which then is only re-filtered.
        /// </summary>
        internal static (int X, int Y) BlockSize(Color32[] px, int w, int h) {
            int gx = 0, gy = 0;
            for (int y = 0; y < h; y++) gx = Runs(gx, i => px[y * w + i], w);
            for (int x = 0; x < w; x++) gy = Runs(gy, i => px[i * w + x], h);
            return (Mathf.Max(1, gx), Mathf.Max(1, gy));
        }

        private static int Runs(int g, System.Func<int, Color32> at, int n) {
            int start = 0;
            for (int i = 1; i <= n; i++) {
                if (i < n && Same(at(i), at(i - 1))) continue;
                g = Gcd(g, i - start);
                start = i;
            }
            return g;
        }

        private static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

        private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);
    }
}
