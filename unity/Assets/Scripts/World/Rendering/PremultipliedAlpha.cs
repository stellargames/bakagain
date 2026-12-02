namespace BakAgain.World.Rendering {
    using System;
    using Unity.Collections;
    using UnityEngine;

    /// <summary>
    /// Sprite textures with soft alpha or smoothing hold premultiplied colour: the sprite shader divides the filtered
    /// sample by its alpha after the cut-out (SpritePass.hlsl), so filtering and mips never average an invisible
    /// texel's colour into an edge (the dark halo and outline of TASK-1166's scaled sheets). Every invisible texel
    /// becomes black. The textures are sRGB, which the GPU decodes before it filters and the shader divides, so the
    /// colour is premultiplied, and the mips averaged, in linear light: Unity's own <c>Apply(updateMipmaps)</c>
    /// averages the encoded bytes, which darkens a half-covered edge texel to about 45% once divided.
    /// Point-sampled art whose every texel is opaque or invisible draws exactly as before.
    /// The work is done in place on the texture's own pixel data (no managed copies) through lookup tables: a
    /// 1656x9080 creature sheet is the size this has to handle. RGBA32 and ARGB32 (what <c>LoadImage</c> makes of a
    /// PNG) are both read as they are.
    /// </summary>
    public static class PremultipliedAlpha {
        private static readonly float[] Linear = BuildLinear();
        // Linear light in 1/65535 steps to the nearest sRGB byte: finer than a byte's linear step even near black.
        private const int EncodeSteps = 65535;
        private static readonly byte[] Encoded = BuildEncoded();

        private static float[] BuildLinear() {
            var table = new float[256];
            for (int i = 0; i < 256; i++) table[i] = Mathf.GammaToLinearSpace(i / 255f);
            return table;
        }

        private static byte[] BuildEncoded() {
            var table = new byte[EncodeSteps + 1];
            int b = 0;
            for (int i = 0; i <= EncodeSteps; i++) {
                float v = i / (float)EncodeSteps;
                while (b < 255 && Linear[b + 1] - v < v - Linear[b]) b++;
                table[i] = (byte)b;
            }
            return table;
        }

        private static byte ToSrgb(float linear) =>
            linear <= 0 ? (byte)0 : linear >= 1 ? (byte)255 : Encoded[(int)(linear * EncodeSteps + 0.5f)];

        /// <summary>Where a texel's colour channels and its alpha sit among its four bytes.</summary>
        internal readonly struct Layout {
            public readonly int R, G, B, A;

            private Layout(int r, int g, int b, int a) {
                R = r;
                G = g;
                B = b;
                A = a;
            }

            public static Layout Of(Texture2D t) => t.format switch {
                TextureFormat.RGBA32 => new Layout(0, 1, 2, 3),
                TextureFormat.ARGB32 => new Layout(1, 2, 3, 0),
                _ => throw new ArgumentException($"'{t.name}' is {t.format}; a sprite texture is RGBA32 or ARGB32.", nameof(t)),
            };
        }

        /// <summary>
        /// Premultiplies <paramref name="t"/>'s mip 0 (straight alpha, readable, sRGB) and rebuilds its mips from it,
        /// box-filtered in linear light. The caller uploads it (<c>Apply(updateMipmaps: false)</c>).
        /// </summary>
        public static void Apply(Texture2D t) {
            if (!t.isDataSRGB) {
                throw new ArgumentException($"'{t.name}' is a linear texture; sprite textures are sRGB.", nameof(t));
            }
            Layout l = Layout.Of(t);
            ForEachChunk(t.GetPixelData<byte>(0), (px, n) => {
                for (int i = 0; i < n; i += 4) {
                    byte a = px[i + l.A];
                    if (a == 0) px[i] = px[i + 1] = px[i + 2] = px[i + 3] = 0;
                    else if (a != 255) Scale(px, i, l, a / 255f);
                }
            });
            int w = t.width, h = t.height;
            NativeArray<byte> level = t.GetPixelData<byte>(0);
            for (int mip = 1; mip < t.mipmapCount; mip++) {
                int dw = Mathf.Max(1, w >> 1), dh = Mathf.Max(1, h >> 1);
                NativeArray<byte> next = t.GetPixelData<byte>(mip);
                byte[] top = new byte[4 * w], bottom = new byte[4 * w], row = new byte[4 * dw];
                for (int y = 0; y < dh; y++) {
                    NativeArray<byte>.Copy(level, 4 * Mathf.Min(2 * y, h - 1) * w, top, 0, top.Length);
                    NativeArray<byte>.Copy(level, 4 * Mathf.Min(2 * y + 1, h - 1) * w, bottom, 0, bottom.Length);
                    for (int x = 0; x < dw; x++) {
                        // 2x <= w - 1 always (dw = w / 2, or w = 1); an odd last column pairs with itself.
                        int p = 8 * x, q = 2 * x + 1 < w ? p + 4 : p, o = 4 * x;
                        int alphaSum = top[p + l.A] + top[q + l.A] + bottom[p + l.A] + bottom[q + l.A];
                        if (alphaSum == 0) {
                            // Premultiplied, all four invisible texels are black: so is their average.
                            row[o] = row[o + 1] = row[o + 2] = row[o + 3] = 0;
                            continue;
                        }
                        row[o + l.R] = Average(top, bottom, p, q, l.R);
                        row[o + l.G] = Average(top, bottom, p, q, l.G);
                        row[o + l.B] = Average(top, bottom, p, q, l.B);
                        row[o + l.A] = (byte)((alphaSum + 2) / 4);
                    }
                    NativeArray<byte>.Copy(row, 0, next, 4 * y * dw, row.Length);
                }
                level = next;
                w = dw;
                h = dh;
            }
        }

        private static byte Average(byte[] top, byte[] bottom, int p, int q, int channel) =>
            ToSrgb((Linear[top[p + channel]] + Linear[top[q + channel]] + Linear[bottom[p + channel]] + Linear[bottom[q + channel]]) / 4);

        // 64 KiB at a time.
        private const int ChunkBytes = 1 << 16;

        /// <summary>
        /// Runs <paramref name="body"/> over <paramref name="pixels"/> a chunk at a time, in a managed copy written
        /// back after: a NativeArray's indexer is checked on every access in the Editor, which made a direct loop over a
        /// 15 M texel sheet take seconds.
        /// </summary>
        internal static void ForEachChunk(NativeArray<byte> pixels, Action<byte[], int> body, bool writeBack = true) {
            var buffer = new byte[Mathf.Min(ChunkBytes, pixels.Length)];
            for (int start = 0; start < pixels.Length; start += buffer.Length) {
                int n = Mathf.Min(buffer.Length, pixels.Length - start);
                NativeArray<byte>.Copy(pixels, start, buffer, 0, n);
                body(buffer, n);
                if (writeBack) NativeArray<byte>.Copy(buffer, 0, pixels, start, n);
            }
        }

        /// <summary>
        /// Sets the texel at byte <paramref name="i"/> to alpha <paramref name="alpha"/>, its premultiplied colour scaled
        /// by the same factor (in linear light), so colour over alpha stays what it was.
        /// </summary>
        internal static void Rescale(byte[] px, int i, Layout l, byte alpha) {
            byte a = px[i + l.A];
            if (a == 0 || alpha == a) return;
            Scale(px, i, l, alpha / (float)a);
            px[i + l.A] = alpha;
        }

        private static void Scale(byte[] px, int i, Layout l, float f) {
            px[i + l.R] = ToSrgb(Linear[px[i + l.R]] * f);
            px[i + l.G] = ToSrgb(Linear[px[i + l.G]] * f);
            px[i + l.B] = ToSrgb(Linear[px[i + l.B]] * f);
        }
    }
}
