namespace BakAgain.World.Rendering {
    using UnityEngine;

    /// <summary>
    /// Sprite textures with soft alpha or smoothing hold premultiplied colour: the sprite shader divides the filtered
    /// sample by its alpha after the cut-out (SpritePass.hlsl), so filtering and mips never average an invisible
    /// texel's colour into an edge (the dark halo and outline of TASK-1166's scaled sheets). Every invisible texel
    /// becomes black. The textures are sRGB, which the GPU decodes before it filters and the shader divides, so the
    /// colour is premultiplied, and the mips averaged, in linear light: Unity's own <c>Apply(updateMipmaps)</c>
    /// averages the encoded bytes, which darkens a half-covered edge texel to about 45% once divided.
    /// Point-sampled art whose every texel is opaque or invisible draws exactly as before.
    /// </summary>
    public static class PremultipliedAlpha {
        private static readonly float[] Linear = BuildLinear();

        private static float[] BuildLinear() {
            var table = new float[256];
            for (int i = 0; i < 256; i++) table[i] = Mathf.GammaToLinearSpace(i / 255f);
            return table;
        }

        /// <summary>
        /// Premultiplies <paramref name="t"/>'s mip 0 (straight alpha, readable) and rebuilds its mips from it, box-filtered
        /// in linear light. The caller uploads it (<c>Apply(updateMipmaps: false)</c>).
        /// </summary>
        public static void Apply(Texture2D t) {
            int w = t.width, h = t.height;
            Color32[] px = t.GetPixels32(0);
            var level = new Vector4[px.Length];
            for (int i = 0; i < px.Length; i++) {
                Color32 c = px[i];
                float a = c.a / 255f;
                level[i] = new Vector4(Linear[c.r] * a, Linear[c.g] * a, Linear[c.b] * a, a);
                if (c.a == 0) px[i] = default;
                else if (c.a < 255) px[i] = Encode(level[i], c.a);
            }
            t.SetPixels32(px, 0);
            for (int mip = 1; mip < t.mipmapCount; mip++) {
                int dw = Mathf.Max(1, w >> 1), dh = Mathf.Max(1, h >> 1);
                var next = new Vector4[dw * dh];
                var out32 = new Color32[next.Length];
                for (int y = 0; y < dh; y++) {
                    int y0 = Mathf.Min(2 * y, h - 1) * w, y1 = Mathf.Min(2 * y + 1, h - 1) * w;
                    for (int x = 0; x < dw; x++) {
                        int x0 = Mathf.Min(2 * x, w - 1), x1 = Mathf.Min(2 * x + 1, w - 1);
                        Vector4 v = (level[y0 + x0] + level[y0 + x1] + level[y1 + x0] + level[y1 + x1]) / 4;
                        next[y * dw + x] = v;
                        out32[y * dw + x] = Encode(v, (byte)Mathf.Round(v.w * 255));
                    }
                }
                t.SetPixels32(out32, mip);
                level = next;
                w = dw;
                h = dh;
            }
        }

        /// <summary>
        /// <paramref name="c"/> with its alpha changed to <paramref name="alpha"/> and its premultiplied colour scaled
        /// by the same factor (in linear light), so colour over alpha stays what it was.
        /// </summary>
        public static Color32 Rescale(Color32 c, byte alpha) {
            if (c.a == 0 || alpha == c.a) return c;
            float f = alpha / (float)c.a;
            return new Color32(ToSrgb(Linear[c.r] * f), ToSrgb(Linear[c.g] * f), ToSrgb(Linear[c.b] * f), alpha);
        }

        private static Color32 Encode(Vector4 linearPremultiplied, byte alpha) =>
            new(ToSrgb(linearPremultiplied.x), ToSrgb(linearPremultiplied.y), ToSrgb(linearPremultiplied.z), alpha);

        // The byte whose linear value is nearest; 0 and 255 beyond the ends.
        private static byte ToSrgb(float v) {
            int lo = 0, hi = 255;
            while (lo < hi) {
                int mid = (lo + hi) / 2;
                if (Linear[mid] < v) lo = mid + 1;
                else hi = mid;
            }
            return (byte)(lo > 0 && v - Linear[lo - 1] < Linear[lo] - v ? lo - 1 : lo);
        }
    }
}
