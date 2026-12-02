namespace BakAgain.World.Rendering {
    using BakAgain.Core;
    using BakAgain.ResourceManagement;
    using BakAgain.Utility;
    using ResourceExtraction.Imaging;
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using UnityEngine;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    /// <summary>
    /// A mod's HD picture for one billboard frame (mod system spec 4.2, HD billboard extension): the
    /// soft-lit <see cref="Base"/>, and the four sun-lit versions the Enhanced sprite shader blends by
    /// where the sun stands. A side the mod does not ship is null.
    /// </summary>
    public sealed class HdFrame {
        public Texture2D Base;
        public Texture2D Front, Left, Right, Back;

        /// <summary>Per-instance size and colour variation from the frame's <c>&lt;i&gt;.json</c>, 0 = none.</summary>
        public float VarySize, VaryColor;

        /// <summary>All four sun-lit versions are there; the shader blends none unless it has them all.</summary>
        public bool HasSun => Front != null && Left != null && Right != null && Back != null;
    }

    /// <summary>
    /// The HD billboard frames the active mods carry, read once per frame key: the mods are fixed until
    /// the next start.
    /// </summary>
    public static class HdFrames {
        /// <summary>The cut-out threshold HD frames are drawn and mipmapped at.</summary>
        public const float AlphaCutoff = 0.5f;

        private static readonly ILogger Logger = LogManager.LoggerFactory.CreateLogger(nameof(HdFrames));
        private static readonly Dictionary<string, HdFrame> Cache = new();
        // The same frames by the file they were read from: aliases send many keys to one file, and
        // those keys share one frame (and so one material) rather than each decoding their own copy.
        private static readonly Dictionary<string, HdFrame> ByPath = new();
        private static readonly string[] Sides = { "front", "left", "right", "back" };

        /// <summary>
        /// The mod's picture for <paramref name="resourceKey"/> (<c>Z01SLOT0.BMX#3</c>, or a creature
        /// in a colour set, <c>MOR1_CS2#7</c>): <c>BMX/&lt;stem&gt;_CS&lt;n&gt;/&lt;i&gt;.png</c>, else
        /// <c>BMX/&lt;stem&gt;/&lt;i&gt;.png</c>, with its <c>&lt;i&gt;.front.png</c> (and left, right,
        /// back) beside it. A broken file costs only that frame.
        /// </summary>
        public static bool TryLoad(string resourceKey, out HdFrame frame) {
            if (!Cache.TryGetValue(resourceKey, out frame)) {
                try {
                    frame = Load(resourceKey);
                } catch (Exception e) {
                    Logger.LogError("HD frame for {Key} skipped: {Reason}", resourceKey, e.Message);
                    frame = null;
                }
                Cache[resourceKey] = frame;
            }
            return frame != null;
        }

        /// <summary>For tests only: forget (and free) every frame read.</summary>
        internal static void ClearCache() {
            foreach (HdFrame f in ByPath.Values) {
                foreach (Texture2D t in new[] { f.Base, f.Front, f.Left, f.Right, f.Back }) {
                    UnityObjectUtil.Destroy(t);
                }
            }
            Cache.Clear();
            ByPath.Clear();
        }

        private static HdFrame Load(string resourceKey) {
            int hash = resourceKey.IndexOf('#');
            if (hash < 0) return null;
            string stem = Path.GetFileNameWithoutExtension(resourceKey[..hash]);
            string index = resourceKey[(hash + 1)..];
            (string shared, int colorSet) = CreatureColorSet.ParseVariantKey(stem);
            string path = null;
            foreach (string set in colorSet >= 0 ? new[] { stem, shared } : new[] { stem }) {
                // The highest layer's file; the per-root alias fallback included.
                if (!OverrideResourceLocator.TryMapKey($"{set}.BMX#{index}", typeof(Texture2D), out string directory,
                        out IReadOnlyList<string> filenames)) {
                    return null;
                }
                path = OverrideResourceLocator.FindAll(directory, filenames[0]).LastOrDefault();
                if (path != null) break;
            }
            if (path == null) return null;
            if (ByPath.TryGetValue(path, out HdFrame known)) return known;

            // The sun-lit versions and the sidecar sit beside the file found, so an alias brings them too.
            string sibling = path[..^".png".Length];
            OverrideResourceProvider.MetaData? meta = OverrideResourceProvider.ReadMetaData(path);
            string[] sidePaths = Sides.Select(side => $"{sibling}.{side}.png").ToArray();
            int present = sidePaths.Count(File.Exists);
            if (present is > 0 and < 4) {
                // The shader blends none unless it has all four: a partial set would only cost memory.
                Logger.LogWarning("HD frame {Path} has {Count} of the four sun-lit versions; drawn without them.", path, present);
            }
            var built = new List<Texture2D>();
            try {
                built.Add(Build(path));
                if (present == 4) {
                    foreach (string side in sidePaths) {
                        built.Add(Build(side));
                    }
                }
            } catch {
                // One undecodable file costs the whole frame: free what was built for it.
                foreach (Texture2D t in built) {
                    UnityObjectUtil.Destroy(t);
                }
                throw;
            }
            return ByPath[path] = new HdFrame {
                Base = built[0],
                Front = built.ElementAtOrDefault(1), Left = built.ElementAtOrDefault(2),
                Right = built.ElementAtOrDefault(3), Back = built.ElementAtOrDefault(4),
                VarySize = Variation(meta?.VarySize),
                VaryColor = Variation(meta?.VaryColor),
            };
        }

        /// <summary>A sidecar variation, kept within [0, 0.9]: at 1 or more a billboard would shrink to nothing or flip.</summary>
        private static float Variation(double? fraction) => Mathf.Clamp((float)(fraction ?? 0), 0f, 0.9f);

        private static Texture2D Build(string path) {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true) {
                name = Path.GetFileName(path),
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                wrapMode = TextureWrapMode.Clamp,
            };
            if (!t.LoadImage(File.ReadAllBytes(path))) {
                UnityObjectUtil.Destroy(t);
                throw new InvalidDataException($"'{path}' is not a decodable PNG.");
            }
            Smooth(t);
            t.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return t;
        }

        /// <summary>
        /// The one smoothed-sprite path, for HD frames and finer creature sheets: <paramref name="t"/>'s mip 0
        /// (straight alpha, readable, with a mip chain) premultiplied, its mips built from it and scaled for coverage
        /// at <see cref="AlphaCutoff"/>, which is what a mipmapped sprite is cut at
        /// (WorldRenderProfile.CreateSpriteMaterial). Not uploaded.
        /// </summary>
        internal static void Smooth(Texture2D t) {
            PremultipliedAlpha.Apply(t);
            PreserveCoverage(t, AlphaCutoff);
        }

        /// <summary>
        /// Plain mips average alpha, so a cut-out thins and vanishes with distance. Scales each mip's
        /// alpha so as much of it reaches <paramref name="cutoff"/> as of the full-size image, and its premultiplied
        /// colour with it, so colour over alpha (what the sprite shader draws) is unchanged.
        /// </summary>
        internal static void PreserveCoverage(Texture2D t, float cutoff) {
            float threshold = cutoff * 255;
            PremultipliedAlpha.Layout l = PremultipliedAlpha.Layout.Of(t);
            float coverage = Coverage(AlphaHistogram(t.GetPixelData<byte>(0), l), threshold, 1f);
            for (int mip = 1; mip < t.mipmapCount; mip++) {
                Unity.Collections.NativeArray<byte> px = t.GetPixelData<byte>(mip);
                // Coverage depends on alpha alone, so the search counts a histogram, not the pixels.
                int[] histogram = AlphaHistogram(px, l);
                // Binary search for the smallest alpha scale that covers as much as mip 0.
                float lo = 0.5f, hi = 8f;
                for (int i = 0; i < 14; i++) {
                    float scale = (lo + hi) / 2;
                    if (Coverage(histogram, threshold, scale) < coverage) lo = scale;
                    else hi = scale;
                }
                // Rounded, not truncated: a truncated 127.9 would drop below the cutoff it was scaled to reach.
                var scaled = new byte[256];
                for (int a = 0; a < 256; a++) scaled[a] = (byte)Mathf.Min(255, Mathf.Round(a * hi));
                PremultipliedAlpha.ForEachChunk(px, (chunk, n) => {
                    for (int i = 0; i < n; i += 4) PremultipliedAlpha.Rescale(chunk, i, l, scaled[chunk[i + l.A]]);
                });
            }
        }

        private static int[] AlphaHistogram(Unity.Collections.NativeArray<byte> px, PremultipliedAlpha.Layout l) {
            var histogram = new int[256];
            PremultipliedAlpha.ForEachChunk(px, (chunk, n) => {
                for (int i = l.A; i < n; i += 4) histogram[chunk[i]]++;
            }, writeBack: false);
            return histogram;
        }

        private static float Coverage(int[] histogram, float threshold, float scale) {
            long n = 0, total = 0;
            for (int a = 0; a < 256; a++) {
                total += histogram[a];
                if (a * scale >= threshold) n += histogram[a];
            }
            return n / (float)total;
        }
    }
}
