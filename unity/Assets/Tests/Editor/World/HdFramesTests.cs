namespace BakAgain.Tests.Editor.World {
    using BakAgain.Tests.TestSupport;
    using BakAgain.World.Rendering;
    using NUnit.Framework;
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    /// <summary>
    /// A mod's HD billboard frames (mod system spec 4.2, HD billboard extension): which files a frame
    /// key finds, the sun variants, the sidecar's variation, and mips that keep a cut-out's coverage.
    /// </summary>
    [BakAgain.Tests.TestSupport.CheckExpectedLog]
    public class HdFramesTests {
        private TempOverrideDirectory _mods;

        [SetUp]
        public void SetUp() {
            _mods = new TempOverrideDirectory();
            HdFrames.ClearCache();
        }

        [TearDown]
        public void TearDown() {
            HdFrames.ClearCache();
            _mods.Dispose();
        }

        /// <summary>A white <paramref name="width"/> x <paramref name="height"/> PNG at <c>BMX/&lt;folder&gt;/&lt;file&gt;</c>.</summary>
        private void Png(string folder, string file, int width = 4, int height = 8) {
            var t = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var px = new Color32[width * height];
            Array.Fill(px, new Color32(255, 255, 255, 255));
            t.SetPixels32(px);
            byte[] png = t.EncodeToPNG();
            Object.DestroyImmediate(t);
            string dir = Path.Combine(_mods.Root, "BMX", folder);
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, file), png);
        }

        [Test]
        public void TryLoad_NoModFile_False() {
            Assert.IsFalse(HdFrames.TryLoad("Z01SLOT0.BMX#3", out HdFrame frame));
            Assert.IsNull(frame);
        }

        [Test]
        public void TryLoad_PlainPng_NoSun() {
            Png("Z01SLOT0", "3.png");

            Assert.IsTrue(HdFrames.TryLoad("Z01SLOT0.BMX#3", out HdFrame frame));
            Assert.IsNotNull(frame.Base);
            Assert.IsFalse(frame.HasSun);
            Assert.IsNull(frame.Front);
            Assert.AreEqual(0f, frame.VarySize);
            Assert.AreEqual(0f, frame.VaryColor);
        }

        [Test]
        public void TryLoad_FourVariants_HasSun() {
            Png("Z01SLOT0", "3.png");
            foreach (string side in new[] { "front", "left", "right", "back" }) {
                Png("Z01SLOT0", $"3.{side}.png");
            }

            Assert.IsTrue(HdFrames.TryLoad("Z01SLOT0.BMX#3", out HdFrame frame));
            Assert.IsTrue(frame.HasSun);
            Assert.IsNotNull(frame.Front);
            Assert.IsNotNull(frame.Left);
            Assert.IsNotNull(frame.Right);
            Assert.IsNotNull(frame.Back);
        }

        [Test]
        public void TryLoad_ColourSetFolderPreferred() {
            Png("MOR1_CS2", "7.png", 4, 8);
            Png("MOR1", "7.png", 16, 16);

            Assert.IsTrue(HdFrames.TryLoad("MOR1_CS2#7", out HdFrame frame));
            Assert.AreEqual(4, frame.Base.width, "the colour set's own picture, not the shared one");
        }

        [Test]
        public void TryLoad_FallsBackToSharedFolder() {
            Png("MOR1", "7.png", 16, 16);

            Assert.IsTrue(HdFrames.TryLoad("MOR1_CS2#7", out HdFrame frame));
            Assert.AreEqual(16, frame.Base.width);
        }

        [Test]
        public void TryLoad_SidecarVariation() {
            Png("Z01SLOT0", "3.png");
            File.WriteAllText(Path.Combine(_mods.Root, "BMX", "Z01SLOT0", "3.json"),
                "{ \"ScaleX\": 1, \"ScaleY\": 1, \"VarySize\": 0.08, \"VaryColor\": 0.05 }");

            Assert.IsTrue(HdFrames.TryLoad("Z01SLOT0.BMX#3", out HdFrame frame));
            Assert.AreEqual(0.08f, frame.VarySize, 1e-6f);
            Assert.AreEqual(0.05f, frame.VaryColor, 1e-6f);
        }

        [Test]
        public void TryLoad_SidecarVariation_KeptBelowOne() {
            // At 1 or more a billboard's size or colour factor reaches zero or goes negative.
            Png("Z01SLOT0", "3.png");
            File.WriteAllText(Path.Combine(_mods.Root, "BMX", "Z01SLOT0", "3.json"),
                "{ \"ScaleX\": 1, \"ScaleY\": 1, \"VarySize\": 1.5, \"VaryColor\": -0.2 }");

            Assert.IsTrue(HdFrames.TryLoad("Z01SLOT0.BMX#3", out HdFrame frame));
            Assert.AreEqual(0.9f, frame.VarySize, 1e-6f);
            Assert.AreEqual(0f, frame.VaryColor);
        }

        [Test]
        public void TryLoad_PartialSunSet_PlainFrameLoggedOnce() {
            Png("Z01SLOT0", "3.png");
            Png("Z01SLOT0", "3.front.png");
            Png("Z01SLOT0", "3.left.png");
            File.WriteAllText(Path.Combine(_mods.Root, "aliases.json"), "{ \"BMX/Z02SLOT1/4\": \"BMX/Z01SLOT0/3\" }");
            BakAgain.Tests.TestSupport.ExpectedLog.Expect(LogType.Warning, new Regex("has 2 of the four sun-lit versions"));

            Assert.IsTrue(HdFrames.TryLoad("Z01SLOT0.BMX#3", out HdFrame frame));
            Assert.IsTrue(HdFrames.TryLoad("Z02SLOT1.BMX#4", out _), "the same file by another key: not logged again");

            Assert.IsFalse(frame.HasSun);
            Assert.IsNull(frame.Front, "not loaded: the shader would not use it");
            Assert.IsNull(frame.Left);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void TryLoad_TextureHasMips() {
            Png("Z01SLOT0", "3.png", 16, 16);

            Assert.IsTrue(HdFrames.TryLoad("Z01SLOT0.BMX#3", out HdFrame frame));
            Assert.AreEqual(5, frame.Base.mipmapCount, "16, 8, 4, 2, 1");
        }

        [UnityTest]
        public IEnumerator TryLoad_BrokenSunSide_FreesWhatWasBuilt() {
            Png("Z01SLOT0", "9137.png");
            foreach (string side in new[] { "front", "left", "right", "back" }) {
                Png("Z01SLOT0", $"9137.{side}.png");
            }
            File.WriteAllText(Path.Combine(_mods.Root, "BMX", "Z01SLOT0", "9137.right.png"), "not a png");
            BakAgain.Tests.TestSupport.ExpectedLog.Expect(LogType.Error, new Regex("HD frame for Z01SLOT0.BMX#9137 skipped"));

            Assert.IsFalse(HdFrames.TryLoad("Z01SLOT0.BMX#9137", out _));
            yield return null; // Destroy lands at the end of the frame

            string[] left = Resources.FindObjectsOfTypeAll<Texture2D>().Where(t => t.name.StartsWith("9137.")).Select(t => t.name).ToArray();
            CollectionAssert.IsEmpty(left, "the base and the sides built before the broken one are freed");
        }

        [Test]
        public void TryLoad_AliasedKeys_ShareOneFrame() {
            Png("Z01SLOT0", "3.png");
            File.WriteAllText(Path.Combine(_mods.Root, "aliases.json"), "{ \"BMX/Z02SLOT1/4\": \"BMX/Z01SLOT0/3\" }");

            Assert.IsTrue(HdFrames.TryLoad("Z01SLOT0.BMX#3", out HdFrame direct));
            Assert.IsTrue(HdFrames.TryLoad("Z02SLOT1.BMX#4", out HdFrame aliased), "the alias reaches the file");
            Assert.AreSame(direct, aliased, "one file, one frame: not a second decoded copy");
        }

        [Test]
        public void Mips_PreserveCoverage() {
            // Fine noise (r^2) under a coarse random envelope, its mean below the cutoff everywhere: plain
            // box-filtered mips lose the speckle that reaches the cutoff, the thinning a tree shows with
            // distance. The envelope (one value per 16x16 block) keeps the small mips' alphas spread out.
            const int size = 256, block = 16;
            var t = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true);
            var px = new Color32[size * size];
            var random = new System.Random(1);
            var envelope = new double[(size / block) * (size / block)];
            for (int i = 0; i < envelope.Length; i++) envelope[i] = random.NextDouble();
            for (int y = 0; y < size; y++) {
                for (int x = 0; x < size; x++) {
                    double r = random.NextDouble();
                    double e = envelope[(y / block) * (size / block) + x / block];
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(255 * Math.Min(1, 1.2 * e * r * r)));
                }
            }
            t.SetPixels32(px);
            t.Apply(updateMipmaps: true);

            HdFrames.PreserveCoverage(t, HdFrames.AlphaCutoff);

            float full = Coverage(t, 0);
            // Down to 16x16; below that one pixel is more than the 2% tolerance.
            for (int mip = 1; size >> mip >= block; mip++) {
                Assert.AreEqual(full, Coverage(t, mip), 0.02f, $"mip {mip}");
            }
            Object.DestroyImmediate(t);
        }

        /// <summary>
        /// Premultiplied in linear light, which is where the GPU filters an sRGB texture and the sprite shader
        /// divides: opaque texels are untouched, invisible ones black, a soft one's linear colour scaled by its alpha.
        /// </summary>
        [TestCase(TextureFormat.RGBA32)]
        [TestCase(TextureFormat.ARGB32)] // what LoadImage makes of a PNG
        public void Premultiply_InLinearLight_OpaqueUntouched(TextureFormat format) {
            var t = new Texture2D(3, 1, format, mipChain: false);
            t.SetPixels32(new[] { new Color32(200, 100, 50, 255), new Color32(0, 255, 0, 0), new Color32(200, 100, 50, 128) });

            PremultipliedAlpha.Apply(t);

            Color32[] px = t.GetPixels32();
            Assert.AreEqual(new Color32(200, 100, 50, 255), px[0], "opaque: untouched, so point-sampled art draws as before");
            Assert.AreEqual(new Color32(0, 0, 0, 0), px[1], "invisible: black");
            Assert.AreEqual(128, px[2].a);
            Assert.AreEqual(Linear(200) * 128 / 255f, Linear(px[2].r), 0.004f);
            Assert.AreEqual(Linear(100) * 128 / 255f, Linear(px[2].g), 0.004f);
            Object.DestroyImmediate(t);
        }

        /// <summary>The premultiplication is in sRGB-decoded light, so a linear texture would get the wrong curve.</summary>
        [Test]
        public void Premultiply_RefusesALinearTexture() {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: true);

            Assert.Throws<ArgumentException>(() => PremultipliedAlpha.Apply(t));
            Object.DestroyImmediate(t);
        }

        /// <summary>
        /// A sprite file whose bytes LoadImage reads into another format (a JPEG named .png: RGB24; every PNG, 16-bit
        /// too, comes out ARGB32) is converted, not dropped as an undrawable frame: 0.8.5 read any format through
        /// GetPixels32. Its name, mips and sRGB are kept.
        /// </summary>
        [Test]
        public void ASpriteInAnotherFormatIsConvertedNotDropped() {
            var source = new Texture2D(8, 8, TextureFormat.RGB24, mipChain: false);
            source.SetPixels32(Enumerable.Repeat(new Color32(200, 100, 50, 255), 64).ToArray());
            byte[] jpg = source.EncodeToJPG(100);
            Object.DestroyImmediate(source);
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true) { name = "frame.png" };
            Assert.IsTrue(t.LoadImage(jpg));
            Assert.AreEqual(TextureFormat.RGB24, t.format, "control: LoadImage keeps a JPEG's format");
            int mips = t.mipmapCount;

            HdFrames.Smooth(t);

            Assert.AreEqual(TextureFormat.RGBA32, t.format);
            Assert.AreEqual("frame.png", t.name);
            Assert.AreEqual(mips, t.mipmapCount);
            Assert.IsTrue(t.isDataSRGB);
            foreach (Color32 c in t.GetPixels32()) {
                Assert.AreEqual(255, c.a);
                Assert.AreEqual(200, c.r, 3);
                Assert.AreEqual(100, c.g, 3);
                Assert.AreEqual(50, c.b, 3);
            }
            Object.DestroyImmediate(t);
        }

        /// <summary>Scaling a mip's alpha for coverage scales its premultiplied colour too, so rgb/a stays the colour.</summary>
        [Test]
        public void PreserveCoverage_KeepsTheStraightColour() {
            const int size = 64;
            var t = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true);
            var px = new Color32[size * size];
            var random = new System.Random(2);
            for (int i = 0; i < px.Length; i++) {
                px[i] = new Color32(200, 100, 50, (byte)(255 * Math.Pow(random.NextDouble(), 3)));
            }
            t.SetPixels32(px);
            PremultipliedAlpha.Apply(t);

            HdFrames.PreserveCoverage(t, HdFrames.AlphaCutoff);

            for (int mip = 1; mip < t.mipmapCount; mip++) {
                foreach (Color32 c in t.GetPixels32(mip)) {
                    if (c.a < HdFrames.AlphaCutoff * 255) continue;
                    Assert.AreEqual(Linear(200), Linear(c.r) * 255 / c.a, 0.03f, $"mip {mip} red over alpha");
                    Assert.AreEqual(Linear(100), Linear(c.g) * 255 / c.a, 0.03f, $"mip {mip} green over alpha");
                }
            }
            Object.DestroyImmediate(t);
        }

        /// <summary>A smoothed (mipmapped) sprite is cut at the HD frames' cutoff; point-sampled art keeps the shader's.</summary>
        [Test]
        public void ASmoothedSpriteMaterialCutsAtHalf() {
            var smooth = new Texture2D(4, 4, TextureFormat.RGBA32, mipChain: true) { filterMode = FilterMode.Trilinear };
            // Keyed on the filtering, not the mips: a point-sampled texture is cut as before even with a mip chain.
            var point = new Texture2D(4, 4, TextureFormat.RGBA32, mipChain: true) { filterMode = FilterMode.Point };
            var profile = new WorldRenderProfile();

            Material smoothMat = profile.CreateSpriteMaterial(smooth);
            Material pointMat = profile.CreateSpriteMaterial(point);

            Assert.AreEqual(HdFrames.AlphaCutoff, smoothMat.GetFloat("_AlphaCutoff"));
            Assert.AreEqual(0.01f, pointMat.GetFloat("_AlphaCutoff"), 1e-6f);
            Object.DestroyImmediate(smoothMat);
            Object.DestroyImmediate(pointMat);
            Object.DestroyImmediate(smooth);
            Object.DestroyImmediate(point);
        }

        private static float Linear(byte srgb) => Mathf.GammaToLinearSpace(srgb / 255f);

        private static float Coverage(Texture2D t, int mip) {
            Color32[] px = t.GetPixels32(mip);
            int n = 0;
            foreach (Color32 c in px) {
                if (c.a >= HdFrames.AlphaCutoff * 255) n++;
            }
            return n / (float)px.Length;
        }
    }
}
