namespace BakAgain.World.Rendering {
    using System;
    using UnityEngine;

    /// <summary>
    /// Sprite textures with soft alpha or smoothing hold premultiplied colour: the sprite shader divides the filtered
    /// sample by its alpha after the cut-out (SpritePass.hlsl), so filtering and mips never average an invisible
    /// texel's colour into an edge (the dark halo and outline of TASK-1166's scaled sheets). Every invisible texel
    /// becomes black. The textures are sRGB, which the GPU decodes before it filters and the shader divides, so the
    /// colour is premultiplied, and the mips averaged, in linear light: Unity's own <c>Apply(updateMipmaps)</c>
    /// averages the encoded bytes, which darkens a half-covered edge texel to about 45% once divided.
    /// Point-sampled art whose every texel is opaque or invisible draws exactly as before.
    /// The work is done in place on the texture's own pixel data, through spans (a NativeArray's indexer is checked on
    /// every access in the Editor) and lookup tables: a 1656x9080 creature sheet is the size this has to handle.
    /// </summary>
    public static class PremultipliedAlpha {
        // sRGB byte to linear light, and linear light in 1/65535 steps back to the nearest byte.
        private static readonly float[] Linear = new float[256];
        private static readonly byte[] Encoded = new byte[65536];

        static PremultipliedAlpha() {
            for (int i = 0; i < Linear.Length; i++) Linear[i] = Mathf.GammaToLinearSpace(i / 255f);
            for (int i = 0; i < Encoded.Length; i++) Encoded[i] = (byte)(Mathf.LinearToGammaSpace(i / 65535f) * 255f + 0.5f);
        }

        /// <summary>
        /// Where the alpha sits among a texel's four bytes, the colour being the other three: RGBA32, or ARGB32 (what
        /// <c>LoadImage</c> makes of a PNG).
        /// </summary>
        internal static int AlphaByte(Texture2D t) => t.format switch {
            TextureFormat.RGBA32 => 3,
            TextureFormat.ARGB32 => 0,
            _ => throw new ArgumentException($"'{t.name}' is {t.format}; a sprite texture is RGBA32 or ARGB32.", nameof(t)),
        };

        /// <summary>
        /// Premultiplies <paramref name="t"/>'s mip 0 (straight alpha, readable, sRGB; another format is first made
        /// RGBA32) and rebuilds its mips from it, box-filtered in linear light. The caller uploads it
        /// (<c>Apply(updateMipmaps: false)</c>).
        /// </summary>
        public static void Apply(Texture2D t) {
            // LoadImage keeps a JPEG's RGB24 (any PNG comes out ARGB32): convert rather than drop the sprite.
            if (t.format is not (TextureFormat.RGBA32 or TextureFormat.ARGB32)) {
                Color32[] px = t.GetPixels32();
                t.Reinitialize(t.width, t.height, TextureFormat.RGBA32, t.mipmapCount > 1);
                t.SetPixels32(px);
            }
            if (!t.isDataSRGB) {
                throw new ArgumentException($"'{t.name}' is a linear texture; sprite textures are sRGB.", nameof(t));
            }
            int alpha = AlphaByte(t), color = alpha == 0 ? 1 : 0;
            Span<byte> src = t.GetPixelData<byte>(0).AsSpan();
            for (int i = 0; i < src.Length; i += 4) {
                byte a = src[i + alpha];
                if (a == 0) src[i] = src[i + 1] = src[i + 2] = src[i + 3] = 0;
                else if (a != 255) Scale(src.Slice(i + color, 3), a / 255f);
            }
            float[] linear = Linear;
            byte[] encoded = Encoded;
            int w = t.width, h = t.height;
            for (int mip = 1; mip < t.mipmapCount; mip++) {
                int dw = Mathf.Max(1, w >> 1), dh = Mathf.Max(1, h >> 1);
                Span<byte> dst = t.GetPixelData<byte>(mip).AsSpan();
                // To the texel on the right and the one in the next row; a level one texel wide or high averages itself.
                int right = w > 1 ? 4 : 0, down = h > 1 ? 4 * w : 0;
                for (int y = 0; y < dh; y++) {
                    int p = 8 * y * w, o = 4 * y * dw;
                    for (int x = 0; x < dw; x++, p += 8, o += 4) {
                        int q = p + right, r = p + down, s = q + down;
                        int alphaSum = src[p + alpha] + src[q + alpha] + src[r + alpha] + src[s + alpha];
                        if (alphaSum == 0) {
                            dst[o] = dst[o + 1] = dst[o + 2] = dst[o + 3] = 0;
                            continue;
                        }
                        dst[o + alpha] = (byte)((alphaSum + 2) / 4);
                        for (int c = color; c < color + 3; c++) {
                            float sum = linear[src[p + c]] + linear[src[q + c]] + linear[src[r + c]] + linear[src[s + c]];
                            dst[o + c] = encoded[(int)(sum * (65535f / 4) + 0.5f)];
                        }
                    }
                }
                src = dst;
                w = dw;
                h = dh;
            }
        }

        /// <summary>Scales a texel's three colour bytes by <paramref name="f"/> in linear light.</summary>
        internal static void Scale(Span<byte> rgb, float f) {
            for (int c = 0; c < 3; c++) rgb[c] = Encoded[(int)(Mathf.Min(1f, Linear[rgb[c]] * f) * 65535f + 0.5f)];
        }
    }
}
