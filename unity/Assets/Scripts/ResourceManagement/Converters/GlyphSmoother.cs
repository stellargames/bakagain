namespace BakAgain.ResourceManagement.Converters {
    using System.Threading.Tasks;
    using UnityEngine;

    /// <summary>
    /// Redraws a picture glyph (<see cref="FontGlyphConverter"/>'s hard blocks) with round edges at
    /// twice the size, for Enhanced screens: the glyph's own shape and colours, its near-black pixels
    /// becoming the shadow round the symbol. Made at run time from the player's game data, so no
    /// original art is shipped and a mod's font is smoothed the same way.
    /// </summary>
    public static class GlyphSmoother {
        private const int Scale = 2, Margin = 6, Radius = 10;
        private const float Sigma = 4f;   // of the enlarged picture: under half a glyph pixel (10 x 12)
        private const byte InkFrom = 60;  // SPELL.FNT's shadow pen is (16,0,0), its darkest red (77,28,24)

        public static Texture2D Smooth(Texture2D glyph) {
            Color32[] from = glyph.GetPixels32();
            int w = (glyph.width + 2 * Margin) * Scale, h = (glyph.height + 2 * Margin) * Scale;
            // r, g, b of the ink, how much ink, and how much of anything.
            var sum = new float[5][];
            for (int k = 0; k < sum.Length; k++) sum[k] = new float[w * h];
            for (int y = Margin * Scale; y < h - Margin * Scale; y++) {
                for (int x = Margin * Scale; x < w - Margin * Scale; x++) {
                    Color32 c = from[(y / Scale - Margin) * glyph.width + x / Scale - Margin];
                    if (c.a == 0) continue;
                    int i = y * w + x;
                    sum[4][i] = 1f;
                    if (Mathf.Max(c.r, c.g, c.b) < InkFrom) continue;
                    sum[0][i] = c.r; sum[1][i] = c.g; sum[2][i] = c.b; sum[3][i] = 1f;
                }
            }
            Parallel.For(0, sum.Length, k => sum[k] = Blur(Blur(sum[k], w, h, 1, w), w, h, w, h));
            float[] shape = sum[3];
            // The colours once more: at one blur the glyph's own shading reads as blotches.
            Parallel.For(0, 4, k => sum[k] = Blur(Blur(sum[k], w, h, 1, w), w, h, w, h));

            var to = new Color32[w * h];
            for (int i = 0; i < to.Length; i++) {
                float ink = Edge(shape[i]), any = Edge(sum[4][i]);
                float n = Mathf.Max(sum[3][i], 1e-4f);
                var shadow = new Color(48 / 255f, 10 / 255f, 4 / 255f);
                Color c = Color.Lerp(shadow, new Color(sum[0][i] / n / 255f, sum[1][i] / n / 255f, sum[2][i] / n / 255f), ink);
                c.a = Mathf.Max(ink, any);
                to[i] = c;
            }
            var art = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            art.SetPixels32(to);
            art.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            return art;
        }

        /// <summary>The blurred shape cut again a little outside its middle, with a soft step.</summary>
        private static float Edge(float v) => Mathf.Clamp01((v - 0.42f) * 12f);

        private static readonly float[] Weights = new float[2 * Radius + 1];

        static GlyphSmoother() {
            for (int d = -Radius; d <= Radius; d++) Weights[d + Radius] = Mathf.Exp(-d * d / (2f * Sigma * Sigma));
        }

        private static float[] Blur(float[] a, int w, int h, int step, int length) {
            var b = new float[a.Length];
            float weights = 0f;
            for (int d = 0; d < Weights.Length; d++) weights += Weights[d];
            for (int i = 0; i < a.Length; i++) {
                int at = step == 1 ? i % w : i / w;
                float total = 0f;
                int to = Mathf.Min(Radius, length - 1 - at);
                for (int d = Mathf.Max(-Radius, -at); d <= to; d++) total += Weights[d + Radius] * a[i + d * step];
                b[i] = total / weights;
            }
            return b;
        }
    }
}
