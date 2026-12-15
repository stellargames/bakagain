namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.RegularExpressions;
    using BakAgain.Combat;
    using BakAgain.Core;
    using BakAgain.Tests.Editor.Core.Fixtures;
    using BakAgain.Tests.TestSupport;
    using BakAgain.World;
    using BakAgain.World.Converters;
    using BakAgain.World.Encounters;
    using BakAgain.World.Rendering;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using GameData.Resources.Creature;
    using GameData.Resources.Image;
    using GameData.Resources.Palette;
    using GameData.Resources.World;
    using NUnit.Framework;
    using ResourceExtraction.Aseprite;
    using ResourceExtraction.Imaging;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Color = UnityEngine.Color;

    /// <summary>
    /// A creature package (TASK-1166, layer 2) is drawn and animated from its sheet: the actor builder picks it once,
    /// and the standing sprite, the swing, the collapse and the corpse all show the package's frames. A synthetic
    /// "goblin" (creature 7): a COMBAT.TBL entry whose frames are 10x10 original pixels with the feet at (5, 9), and a
    /// package whose 10x10 frames have the same anchor, so the two must stand on the same spot at the same size.
    /// </summary>
    [BakAgain.Tests.TestSupport.CheckExpectedLog]
    public class CreaturePackageDrawTests {
        private const int Goblin = 7;
        private const int FrameW = 10, FrameH = 10, AnchorX = 5, AnchorY = 9, Extent = 64;

        // Sheet frames: idle_0 0-2, idle_2 3-5, idle_4 6-8, swing_0 9-12, death_0 13-15.
        private static readonly (string Name, int From, int To, string Direction)[] Tags = {
            ("idle_0", 0, 2, "pingpong"), ("idle_2", 3, 5, "pingpong"), ("idle_4", 6, 8, "pingpong"),
            ("swing_0", 9, 12, "forward"), ("death_0", 13, 15, "forward"),
        };
        private const int SheetFrames = 16;

        private FakeResourceProviderService _provider;
        private WorldEntityRenderContext _ctx;
        private GameObject _parent;
        private ExpectedLog.Capture _packageNotes;
        private bool _enhanced;

        [SetUp]
        public void SetUp() {
            CreaturePackages.Forget();
            _packageNotes = ExpectedLog.CaptureAll(new Regex("Creature package '[^']+': "));
            _provider = new FakeResourceProviderService();
            _provider.Register("COMBAT.TBL", Table());
            _provider.Register("BNAMES.DAT", new CreatureBitmaps("BNAMES.DAT") {
                Creatures = new List<CreatureSprite> {
                    new() { CreatureId = Goblin, Name = "gob", SpriteKeys = new List<string> { "GOB1", "GOB2" } },
                },
            });
            _provider.Register("GOB1.BMX", Images("GOB1", 27));
            _provider.Register("GOB2.BMX", Images("GOB2", 12));
            var z01 = new PaletteResource(CreaturePackages.ReferencePaletteKey);
            for (int i = 0; i < 256; i++) {
                z01.Colors[i] = new GameData.Resources.Palette.Color((byte)i, (byte)i, (byte)i);
            }
            _provider.Register(CreaturePackages.ReferencePaletteKey, z01);
            _ctx = NewContext();
            _parent = new GameObject(nameof(CreaturePackageDrawTests));
            _enhanced = GameOptions.Enhanced;
        }

        [TearDown]
        public void TearDown() {
            GameOptions.Enhanced = _enhanced;
            _packageNotes?.Dispose();
            Object.DestroyImmediate(_parent);
            _ctx.Dispose();
            CreaturePackages.Forget();
        }

        [UnityTest]
        public IEnumerator APackageGoblinSwingsThroughItsTagFrames() => UniTask.ToCoroutine(async () => {
            UsePackage();
            (GameObject go, EncounterActorSpriteBuilder builder) = await BuildAsync(downed: false);

            var swing = go.AddComponent<AttackSwing>();
            var seen = new List<int>();
            UniTask play = swing.Play(_ctx, builder.AttackMeshesFor(Goblin), builder.AttackSetFor(Goblin), 0, Extent);
            while (swing.Running) {
                if (swing.CurrentFrame >= 0 && (seen.Count == 0 || seen[^1] != swing.CurrentFrame)) {
                    seen.Add(swing.CurrentFrame);
                }
                await UniTask.Yield();
            }
            await play;

            CollectionAssert.AreEqual(new[] { 9, 10, 11, 12 }, seen, "the swing_0 tag's frames, in order");
            Assert.IsTrue(swing.Holding, "an attack holds its last picture");
            Assert.AreEqual(12, FrameOnScreen(go), "and the last picture is the tag's last frame");
        });

        [UnityTest]
        public IEnumerator APackageGoblinStandsWhereTheOriginalStood() => UniTask.ToCoroutine(async () => {
            (GameObject original, _) = await BuildAsync(downed: false);
            Bounds before = DrawnQuad(original);

            CreaturePackages.Forget();
            UsePackage();
            (GameObject package, _) = await BuildAsync(downed: false);
            Bounds after = DrawnQuad(package);

            Assert.IsNotNull(package.GetComponent<DirectionalSprite>().Package, "drawn from the package");
            Assert.AreEqual(0, FrameOnScreen(package), "standing: idle_0's first frame");
            Assert.That(Vector3.Distance(before.min, after.min), Is.LessThan(0.01f), $"{before} vs {after}");
            Assert.That(Vector3.Distance(before.max, after.max), Is.LessThan(0.01f), $"{before} vs {after}");
        });

        /// <summary>creature.json's FrameSizes gives a frame its own world size per original pixel (the original sizes
        /// each frame by its own SizeScale): the standing frame (the builder's billboard) and a swing frame (the
        /// sprite's) are drawn at their own size, a frame without an entry at the package's (the median, 6.4 here).</summary>
        [UnityTest]
        public IEnumerator AFrameWithItsOwnSizeIsDrawnAtThatSize() => UniTask.ToCoroutine(async () => {
            (GameObject original, _) = await BuildAsync(downed: false);
            Vector3 originalSize = DrawnQuad(original).size;

            CreaturePackages.Forget();
            UsePackage("{\"Scale\":1,\"Anchor\":[5,9],\"FrameSizes\":{\"f0\":12.8,\"f9\":3.2}}");
            (GameObject package, _) = await BuildAsync(downed: false);
            Assert.AreEqual(0, FrameOnScreen(package));
            Vector3 standing = DrawnQuad(package).size;
            Assert.That(standing.x, Is.EqualTo(originalSize.x * 2).Within(0.001f), "f0 at 12.8 per pixel: twice the median's width");
            Assert.That(standing.y, Is.EqualTo(originalSize.y * 2).Within(0.001f), "and height");

            var sprite = package.GetComponent<DirectionalSprite>();
            (_, _, Vector3 swing) = await sprite.BuildPackageFrameAsync(9, 0);
            (_, _, Vector3 plain) = await sprite.BuildPackageFrameAsync(10, 0);
            Assert.That(swing.x, Is.EqualTo(plain.x / 2).Within(0.0001f), "f9 at 3.2: half the width of f10 at the median");
            Assert.That(swing.y, Is.EqualTo(plain.y / 2).Within(0.0001f));
            Assert.That(Mathf.Abs(package.transform.localScale.x), Is.EqualTo(plain.x * 2).Within(0.0001f),
                "a frame without an entry is the package's size: f0's half");
        });

        [UnityTest]
        public IEnumerator APackageCorpseIsTheLastDeathFrame() => UniTask.ToCoroutine(async () => {
            UsePackage();
            (GameObject go, _) = await BuildAsync(downed: true);
            var corpse = go.GetComponent<ArenaCorpse>();

            Assert.AreEqual(15, FrameOnScreen(go), "the body is death_0's last frame");
            Assert.AreEqual(15, corpse.CollapseLastFrame);

            var fall = go.AddComponent<DeathCollapse>();
            var seen = new List<int>();
            UniTask play = fall.Play(_ctx, corpse.Face, corpse.SetName, corpse.CollapseLastFrame, corpse.Extent);
            while (DeathCollapse.Playing > 0) {
                if (fall.CurrentFrame >= 0 && (seen.Count == 0 || seen[^1] != fall.CurrentFrame)) {
                    seen.Add(fall.CurrentFrame);
                }
                await UniTask.Yield();
            }
            await play;

            CollectionAssert.AreEqual(new[] { 13, 14, 15 }, seen, "the collapse plays death_0");
            Assert.AreEqual(15, FrameOnScreen(go), "and ends on the body's picture");
        });

        /// <summary>The collapse is mirrored by its death run, as the swing and the corpse are, not by whatever flip the
        /// sprite had: death_0 is the only death facing, so the run plays unmirrored from every octant.</summary>
        [UnityTest]
        public IEnumerator APackageCollapseIsMirroredByItsRun() => UniTask.ToCoroutine(async () => {
            UsePackage();
            (GameObject go, _) = await BuildAsync(downed: true);
            var corpse = go.GetComponent<ArenaCorpse>();
            Vector3 s = go.transform.localScale;
            go.transform.localScale = new Vector3(-Mathf.Abs(s.x), s.y, s.z);   // a flip the run does not ask for

            var fall = go.AddComponent<DeathCollapse>();
            await fall.Play(_ctx, corpse.Face, corpse.SetName, corpse.CollapseLastFrame, corpse.Extent);

            Assert.Greater(go.transform.localScale.x, 0f, "death_0 is unmirrored");
        });

        [UnityTest]
        public IEnumerator APackageIdleStepsThroughItsIdleFrames() => UniTask.ToCoroutine(async () => {
            UsePackage();
            (GameObject go, _) = await BuildAsync(downed: false);
            var sprite = go.GetComponent<DirectionalSprite>();

            Assert.AreEqual(3, sprite.GaitStepsPerCell, "three idle frames walk three steps a cell");
            var shown = new List<int>();
            for (int i = 0; i < 4; i++) {
                sprite.AdvanceGait();
                shown.Add(sprite.PackageFrameShown);
            }
            CollectionAssert.AreEqual(new[] { 1, 2, 1, 0 }, shown, "idle_0 ping-pongs");
        });

        [UnityTest]
        public IEnumerator WithoutPackagesNothingChanges() => UniTask.ToCoroutine(async () => {
            (GameObject go, _) = await BuildAsync(downed: false);
            var sprite = go.GetComponent<DirectionalSprite>();

            Assert.IsNull(sprite.Package);
            Assert.AreEqual(3, sprite.GaitStepsPerCell);
            Texture tex = go.GetComponent<MeshRenderer>().sharedMaterial.mainTexture;
            Assert.AreEqual(FrameW * 5, tex.width, "the original's own bitmap");
            (Mesh expected, Vector3 scale) = TblSpriteConverter.BuildBillboard(Face(0, 128), Extent, FrameW * 5, FrameH * 6);
            CollectionAssert.AreEqual(expected.vertices, go.GetComponent<MeshFilter>().sharedMesh.vertices);
            Assert.AreEqual(scale, go.transform.localScale);
            Object.DestroyImmediate(expected);
        });

        [UnityTest]
        public IEnumerator ABrokenSheetDrawsTheOriginalAndLogsOnce() => UniTask.ToCoroutine(async () => {
            using var fullColour = ExpectedLog.CaptureAll(new Regex("Creature sheet '7' is drawn in full colour"));
            _provider.Register($"{Goblin}.CREATURE", CreaturePackageReader.Read($"{Goblin}", Creature, Sheet(), null, new byte[] { 1, 2, 3 }));
            ExpectedLog.Expect(LogType.Error, new Regex("Creature package '7' sheet cannot be drawn.*original"));

            (GameObject first, _) = await BuildAsync(downed: false);
            (GameObject second, _) = await BuildAsync(downed: false);

            Assert.IsNull(first.GetComponent<DirectionalSprite>().Package);
            Assert.IsNull(second.GetComponent<DirectionalSprite>().Package);
            Assert.AreEqual(FrameW * 5, first.GetComponent<MeshRenderer>().sharedMaterial.mainTexture.width, "the original");
        });

        /// <summary>A sheet whose build faults (its colour set's CSn.DAT fails to load) draws the original and says so
        /// once: the fault used to be kept and rethrown to every later actor of the package, so none of them was drawn.</summary>
        [UnityTest]
        public IEnumerator AFaultedSheetBuildDrawsTheOriginalAndLogsOnce() => UniTask.ToCoroutine(async () => {
            _provider.Register("BNAMES.DAT", new CreatureBitmaps("BNAMES.DAT") {
                Creatures = new List<CreatureSprite> {
                    new() { CreatureId = Goblin, Name = "gob", SpriteKeys = new List<string> { "GOB1_CS4", "GOB2_CS4" } },
                },
            });
            UsePackage();
            _provider.RegisterFailure("CS4.DAT", new System.IO.IOException("CS4 gone"));
            using var said = ExpectedLog.CaptureAll(new Regex("Creature package '7' sheet cannot be drawn"));

            (GameObject first, _) = await BuildAsync(downed: false);
            (GameObject second, _) = await BuildAsync(downed: false);

            Assert.AreEqual(1, said.Lines.Count, string.Join(" | ", said.Lines));
            StringAssert.Contains("CS4 gone", said.Lines[0], "the line says why");

            Assert.IsNull(first.GetComponent<DirectionalSprite>().Package, "the original is drawn");
            Assert.IsNull(second.GetComponent<DirectionalSprite>().Package, "and for the next actor too");
            Assert.AreEqual(FrameW * 5, second.GetComponent<MeshRenderer>().sharedMaterial.mainTexture.width, "the original's bitmap");
        });

        [UnityTest]
        public IEnumerator AFaultedLookupDrawsTheOriginalAndLogsOnce() => UniTask.ToCoroutine(async () => {
            _provider.RegisterFailure(CreaturePackages.ReferencePaletteKey, new System.IO.IOException("disk gone"));
            UsePackage();
            ExpectedLog.Expect(LogType.Error, new Regex("Creature package for 7 .*original.*disk gone"));

            (GameObject first, _) = await BuildAsync(downed: false);
            (GameObject second, _) = await BuildAsync(downed: false);

            Assert.IsNull(first.GetComponent<DirectionalSprite>().Package);
            Assert.IsNull(second.GetComponent<DirectionalSprite>().Package);
        });

        /// <summary>Two actors asking for the same sheet while it is still being built share the one build: each
        /// used to build its own and the first texture leaked until the context was disposed.</summary>
        [UnityTest]
        public IEnumerator ConcurrentAsksShareOneSheetBuild() => UniTask.ToCoroutine(async () => {
            UsePackage();
            CreaturePackage package = await CreaturePackages.FindAsync(Goblin, _provider, _parent);
            Assert.IsTrue(CreaturePackages.DrawsAsIndices(package), "control: the indexed path awaits the colour set");
            _ctx.ResourceProvider = new OneFrameLate(_provider);

            UniTask<Texture2D> first = _ctx.PackageSheetTextureAsync(package, 1, _parent);
            UniTask<Texture2D> second = _ctx.PackageSheetTextureAsync(package, 1, _parent);
            Texture2D a = await first, b = await second;

            Assert.IsNotNull(a);
            Assert.AreSame(a, b);
        });

        /// <summary>A sheet still building when the zone's context is disposed is destroyed when it finishes, not kept
        /// in the cleared context, where nothing would ever destroy it.</summary>
        [UnityTest]
        public IEnumerator ASheetFinishingAfterDisposeIsDestroyed() => UniTask.ToCoroutine(async () => {
            UsePackage();
            CreaturePackage package = await CreaturePackages.FindAsync(Goblin, _provider, _parent);
            Assert.IsTrue(CreaturePackages.DrawsAsIndices(package), "control: the indexed path awaits the colour set");
            _ctx.ResourceProvider = new OneFrameLate(_provider);
            int Live() => Resources.FindObjectsOfTypeAll<Texture2D>().Count(t => t.name == package.Id);
            int before = Live();

            UniTask<Texture2D> late = _ctx.PackageSheetTextureAsync(package, 1, _parent);
            _ctx.Dispose();
            Texture2D sheet = await late;

            Assert.IsTrue(sheet == null, "a disposed context hands out no sheet");
            await UniTask.NextFrame();   // Destroy lands at the end of the frame
            Assert.AreEqual(before, Live(), "and the texture built after Dispose is gone");
        });

        /// <summary>A sheet that does not decode is decoded once, not once per actor: the failure is kept. Shown by
        /// making the same bytes decodable after the first ask: the kept answer is still the failure.</summary>
        [UnityTest]
        public IEnumerator AnUndecodableSheetIsDecodedOnce() => UniTask.ToCoroutine(async () => {
            var tiny = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            byte[] png = tiny.EncodeToPNG();
            Object.DestroyImmediate(tiny);
            var bytes = new byte[png.Length];
            CreaturePackage package = CreaturePackageReader.Read($"{Goblin}", Creature, Sheet(), null, bytes);

            Assert.IsNull(await _ctx.PackageSheetTextureAsync(package, 0, _parent), "zeros do not decode");
            System.Array.Copy(png, bytes, png.Length);
            Assert.IsNull(await _ctx.PackageSheetTextureAsync(package, 0, _parent), "the failure is kept");
        });

        private sealed class OneFrameLate : BakAgain.ResourceManagement.IResourceProviderService {
            private readonly BakAgain.ResourceManagement.IResourceProviderService _inner;

            public OneFrameLate(BakAgain.ResourceManagement.IResourceProviderService inner) => _inner = inner;

            public async UniTask<T> LoadAssetAsync<T>(object key, object owner) where T : class {
                await UniTask.Yield();
                return await _inner.LoadAssetAsync<T>(key, owner);
            }

            public void ReleaseAssets(object owner) => _inner.ReleaseAssets(owner);
        }

        /// <summary>
        /// A mirrored run flips the quad about the feet (negative x, as the originals), so the anchor pixel lands on the
        /// same world point either way; on a trimmed frame with the feet off-centre a double flip would miss it.
        /// </summary>
        [Test]
        public void AMirroredRunPlacesTheAnchorWhereTheUnmirroredDoes() {
            const int sheetW = 40, sheetH = 12;
            var frame = new PackageFrame(new SheetRect(20, 1, 6, 9), new SheetRect(2, 1, 6, 9), new SheetSize(10, 10), (3, 9), 1);
            (Mesh mesh, Vector3 scale) = TblSpriteConverter.BuildBillboard(frame, 2.0, sheetW, sheetH);
            try {
                // The anchor's sheet pixel: (rect.X + 3 - 2, rect.Y + 9 - 1) from the top-left, as a Unity UV.
                var anchorUv = new Vector2((20 + 1) / (float)sheetW, 1f - (1 + 8) / (float)sheetH);
                Vector3 local = AtUv(mesh, anchorUv);
                Vector3 plain = Vector3.Scale(local, scale);
                Vector3 mirrored = Vector3.Scale(local, new Vector3(-scale.x, scale.y, scale.z));

                Assert.That(plain.magnitude, Is.LessThan(1e-4f), $"unmirrored anchor at {plain}");
                Assert.That(mirrored.magnitude, Is.LessThan(1e-4f), $"mirrored anchor at {mirrored}");
                Bounds quad = GeometryUtility.CalculateBounds(mesh.vertices, Matrix4x4.Scale(scale));
                Bounds flipped = GeometryUtility.CalculateBounds(mesh.vertices, Matrix4x4.Scale(new Vector3(-scale.x, scale.y, scale.z)));
                Assert.AreEqual(-quad.max.x, flipped.min.x, 1e-5f, "the picture is the mirror image about the feet");
                Assert.AreNotEqual(quad.min.x, flipped.min.x, "the feet are off-centre, so a flip shows");
            } finally {
                Object.DestroyImmediate(mesh);
            }
        }

        /// <summary>In Enhanced a hit is the sprite shader's tint, whatever the art, and the picture keeps its texture
        /// (TASK-1167).</summary>
        [UnityTest]
        public IEnumerator InEnhancedAHitTintsAnyArt([Values("original", "indexed", "full colour")] string art) =>
            UniTask.ToCoroutine(async () => {
                GameObject go = await StandingAsync(art, enhanced: true);
                Texture before = go.GetComponent<Renderer>().sharedMaterial.mainTexture;

                go.GetComponent<DirectionalSprite>().SetTintRung(1);
                await UniTask.DelayFrame(3);
                AssertSame(SpellVfx.HitFlash(1), Flash(go));
                Assert.Greater(Flash(go).a, 0f, "red shows");
                Assert.AreSame(before, go.GetComponent<Renderer>().sharedMaterial.mainTexture);

                go.GetComponent<DirectionalSprite>().SetTintRung(0);
                Assert.AreEqual(0f, Flash(go).a, "and is gone after the hit");
            });

        /// <summary>
        /// A tint left when the action ends clears on its own while the fight waits (TASK-1173): the original redraws
        /// on every pass of the input loop (runCombatEncounter @0x62aaa) and each redraw ticks the recoil (RenderWorldView @0x22069), so
        /// the port ticks it once per arena frame while the arena is idle. No arena redraw comes in this test.
        /// </summary>
        [UnityTest]
        public IEnumerator AHitTintEndsWhileTheFightWaitsForInput([Values] bool enhanced) => UniTask.ToCoroutine(async () => {
            (GameObject go, _) = await StruckInIdleArenaAsync(enhanced, busy: false);
            Texture untinted = go.GetComponent<Renderer>().sharedMaterial.mainTexture;
            go.GetComponent<DirectionalSprite>().SetTintRung(1);
            await UniTask.DelayFrame(3);
            Assert.IsTrue(enhanced ? Flash(go).a > 0f : go.GetComponent<Renderer>().sharedMaterial.mainTexture != untinted,
                "control: the hit shows");

            // Two arena frames are 120 ms at Normal; allow a few.
            await UniTask.Delay(400);
            Assert.AreEqual(0f, Flash(go).a, "no shader tint");
            Assert.AreSame(untinted, go.GetComponent<Renderer>().sharedMaterial.mainTexture, "the untinted picture");
        });

        /// <summary>
        /// A tint held back until the blow lands can be shown after the combatant's timer has run out; it still shows for
        /// two arena frames, as the original's two redraws after the blow, and is gone after them.
        /// </summary>
        [UnityTest]
        public IEnumerator ATintShownAfterItsTimerRanOutShowsForTwoArenaFrames([Values] bool enhanced) => UniTask.ToCoroutine(async () => {
            (GameObject go, var c) = await StruckInIdleArenaAsync(enhanced, busy: false);
            c.HitReactionTimer = 0;
            c.Flags = 0;
            Texture untinted = go.GetComponent<Renderer>().sharedMaterial.mainTexture;
            go.GetComponent<DirectionalSprite>().SetTintRung(1);
            float frame = (float)(1.0 / GameOptions.ArenaFramesPerSecond);
            float shown = Time.time;
            await UniTask.WaitUntil(() => Time.time - shown >= frame * 1.2f);
            Assert.IsTrue(enhanced ? Flash(go).a > 0f : go.GetComponent<Renderer>().sharedMaterial.mainTexture != untinted,
                "still shown one arena frame later");
            await UniTask.WaitUntil(() => Time.time - shown >= frame * 2f + 0.05f);
            Assert.AreEqual(0f, Flash(go).a, "no shader tint after two");
            Assert.AreSame(untinted, go.GetComponent<Renderer>().sharedMaterial.mainTexture, "the untinted picture after two");
        });

        /// <summary>During an action the recoil stays on its redraws: the idle clock does not count it down.</summary>
        [UnityTest]
        public IEnumerator AHitTintIsKeptForItsRedrawsWhileTheArenaIsBusy([Values] bool enhanced) => UniTask.ToCoroutine(async () => {
            (GameObject go, var c) = await StruckInIdleArenaAsync(enhanced, busy: true);
            go.GetComponent<DirectionalSprite>().SetTintRung(1);
            await UniTask.Delay(400);
            Assert.AreEqual(1, c.HitReactionTimer, "not ticked");
            Assert.AreEqual(enhanced, Flash(go).a > 0f, "the tint stays (Enhanced: the shader's)");
        });

        /// <summary>
        /// A recoil timer left without its Knockback flag (a wholesale flag write: a slayer's rising, a summon's first
        /// flags) does not tick, so ending the tint must not wait for it to: it froze the game (0.8.6 review).
        /// </summary>
        [UnityTest]
        public IEnumerator AHitTintEndsWhenTheTimerHasNoKnockbackFlag() => UniTask.ToCoroutine(async () => {
            (GameObject go, var c) = await StruckInIdleArenaAsync(enhanced: true, busy: false);
            c.Flags = 0;
            c.HitReactionTimer = 2;
            go.GetComponent<DirectionalSprite>().SetTintRung(1);

            await UniTask.Delay(400);
            Assert.AreEqual(0f, Flash(go).a, "the tint is cleared");
            Assert.AreEqual(0, c.HitReactionTimer, "the timer is spent");
        });

        /// <summary>
        /// A spell's tint outlives its visual by a few frames (the clear is not awaited, so SpellVfx.Playing is already
        /// false): ending the recoil under it must not wipe it (0.8.6 review). The hit's colour ends after it.
        /// </summary>
        [UnityTest]
        public IEnumerator EndingARecoilKeepsASpellTintStillShowing() => UniTask.ToCoroutine(async () => {
            (GameObject go, _) = await StruckInIdleArenaAsync(enhanced: true, busy: false);
            go.GetComponent<DirectionalSprite>().SetTintRung(1);
            SpellVfx.TintFor(go.GetComponent<Renderer>(), Color.green, 10);   // ~0.6 s

            await UniTask.Delay(350);
            AssertSame(Color.green, Flash(go));
            await UniTask.Delay(700);
            Assert.AreEqual(0f, Flash(go).a, "both are gone after the spell's tint");
        });

        /// <summary>
        /// TASK-1184: two timed spell tints on one sprite. The first timer to finish took the tint off while the
        /// second still counted, so the newer colour vanished early. The original keeps one tint per combatant, the
        /// newest wins, and it ends with the sequence (Spell_PlayProjectileBurst @0x66ffa): it holds until the LAST timer ends.
        /// </summary>
        [UnityTest]
        public IEnumerator AnEarlierTintEndingLeavesTheNewerOneShowing() => UniTask.ToCoroutine(async () => {
            (GameObject go, _) = await StruckInIdleArenaAsync(enhanced: true, busy: false);
            go.GetComponent<DirectionalSprite>().SetTintRung(0);
            Renderer r = go.GetComponent<Renderer>();
            SpellVfx.TintFor(r, Color.green, 4);    // ~0.25 s
            SpellVfx.TintFor(r, Color.red, 16);     // ~1 s

            await UniTask.Delay(550);
            AssertSame(Color.red, Flash(go));
            Assert.IsTrue(SpellVfx.TintPending(r), "the newer tint is still pending");
            await UniTask.Delay(900);
            Assert.AreEqual(0f, Flash(go).a, "gone once the last timer ends");
            Assert.IsFalse(SpellVfx.TintPending(r));
        });

        private async UniTask<(GameObject, GameData.Resources.Combat.Combatant)> StruckInIdleArenaAsync(bool enhanced, bool busy) {
            GameObject go = await StandingAsync("original", enhanced);
            var arena = new GameObject("arena");
            arena.transform.SetParent(_parent.transform);
            go.transform.SetParent(arena.transform);
            ArenaCombatant marker = go.GetComponent<ArenaCombatant>() ?? go.AddComponent<ArenaCombatant>();
            marker.RosterSlot = 0;
            // As the redraw that drew the blow leaves it: one tick spent (WorldRuntime ticks after the draw).
            var c = new GameData.Resources.Combat.Combatant {
                Flags = GameData.Resources.Combat.CombatantFlags.Knockback, HitReactionTimer = 1, HitReactionRemap = 1,
                AnimDelay = 1000,   // the idle gait holds its frame, so the picture changes only with the tint
            };
            arena.AddComponent<ArenaIdleAnimator>().Bind((slot, party) => c, n => 0, () => busy);
            return (go, c);
        }

        [UnityTest]
        public IEnumerator InEnhancedAHitBuildsNoSecondSheet() => UniTask.ToCoroutine(async () => {
            GameObject go = await StandingAsync("indexed", enhanced: true);
            string id = go.GetComponent<DirectionalSprite>().Package.Id;
            int Live() => Resources.FindObjectsOfTypeAll<Texture2D>().Count(t => t.name == id);
            int before = Live();
            Assert.Greater(before, 0, "control: the sheet is found by its name");
            for (int rung = 1; rung <= 4; rung++) {
                go.GetComponent<DirectionalSprite>().SetTintRung(rung);
                await UniTask.DelayFrame(3);
            }
            Assert.AreEqual(before, Live());
        });

        [UnityTest]
        public IEnumerator InClassicAHitSwapsTheTexture([Values("original", "indexed")] string art) =>
            UniTask.ToCoroutine(async () => {
                GameObject go = await StandingAsync(art, enhanced: false);
                Texture before = go.GetComponent<Renderer>().sharedMaterial.mainTexture;
                go.GetComponent<DirectionalSprite>().SetTintRung(1);
                await UniTask.DelayFrame(3);
                Assert.AreNotSame(before, go.GetComponent<Renderer>().sharedMaterial.mainTexture);
                Assert.AreEqual(0f, Flash(go).a);
            });

        /// <summary>
        /// Classic's hit flash on a package builds the frame it shows, not the whole sheet again: a big sheet per colour
        /// set and rung ran to hundreds of MB a fight (0.8.6 review). The same billboard, its UVs over the frame.
        /// </summary>
        [UnityTest]
        public IEnumerator InClassicAHitBuildsOnlyTheFrameItShows() => UniTask.ToCoroutine(async () => {
            GameObject go = await StandingAsync("indexed", enhanced: false);
            Bounds bounds = go.GetComponent<MeshFilter>().sharedMesh.bounds;
            Vector3 scale = go.transform.localScale;
            go.GetComponent<DirectionalSprite>().SetTintRung(1);
            await UniTask.DelayFrame(3);

            var tex = (Texture2D)go.GetComponent<Renderer>().sharedMaterial.mainTexture;
            Assert.AreEqual((FrameW, FrameH), (tex.width, tex.height), "one frame");
            Mesh mesh = go.GetComponent<MeshFilter>().sharedMesh;
            Assert.AreEqual(bounds.size, mesh.bounds.size);
            Assert.AreEqual(scale, go.transform.localScale);
            Assert.AreEqual(0f, mesh.uv.Min(uv => Mathf.Min(uv.x, uv.y)), 1e-5f);
            Assert.AreEqual(1f, mesh.uv.Max(uv => Mathf.Max(uv.x, uv.y)), 1e-5f);
            Assert.AreEqual(1f / 255f, tex.GetPixel(FrameW / 2, FrameH / 2).r, 1e-3f, "the frame's own pens");
        });

        [UnityTest]
        public IEnumerator ARedrawWithoutAHitLeavesASpellTint() => UniTask.ToCoroutine(async () => {
            GameObject go = await StandingAsync("original", enhanced: true);
            SpellVfx.SetSpriteFlash(go.GetComponent<Renderer>(), SpellVfx.TintBlue);
            go.GetComponent<DirectionalSprite>().SetTintRung(0);
            AssertSame(SpellVfx.TintBlue, Flash(go));
        });

        /// <summary>The flash is set as a spell's burst ends, two frames before the burst's own tint comes off.</summary>
        [UnityTest]
        public IEnumerator ASpellsTintEndingLeavesAHitFlash([Values] bool enhanced) => UniTask.ToCoroutine(async () => {
            GameObject go = await StandingAsync("original", enhanced);
            var renderer = go.GetComponent<Renderer>();
            SpellVfx.SetSpriteFlash(renderer, SpellVfx.TintBlue);
            go.GetComponent<DirectionalSprite>().SetTintRung(1);
            SpellVfx.EndSpellTint(renderer);
            AssertSame(enhanced ? SpellVfx.HitFlash(1) : Color.clear, Flash(go));
        });

        [Test]
        public void AMultipleOfFiveIsNoFlash() {
            Assert.AreEqual(0f, SpellVfx.HitFlash(0).a);
            Assert.AreEqual(0f, SpellVfx.HitFlash(5).a);
            Assert.AreEqual(0f, SpellVfx.HitFlash(10).a);
            Assert.AreEqual(SpellVfx.HitFlash(1), SpellVfx.HitFlash(6));
            Assert.AreEqual(4, Enumerable.Range(1, 4).Select(SpellVfx.HitFlash).Where(c => c.a > 0).Distinct().Count(), "four colours");
        }

        /// <summary>A package whose frames all name the original's images (<c>export-creature --by-reference</c>'s
        /// shape) swings through the same pixels as one with those images pasted into its sheet.</summary>
        [UnityTest]
        public IEnumerator AByReferenceGoblinIsDrawnLikeTheOriginal() => UniTask.ToCoroutine(async () => {
            _provider.Register("GOB1.BMX", Images("GOB1", SheetFrames, i => (byte)(i + 2)));
            UsePackage(frameIndex: i => (byte)(i + 2));
            (GameObject full, EncounterActorSpriteBuilder fullBuilder) = await BuildAsync(downed: false);
            Color32[] want = SheetPixels(full);

            CreaturePackages.Forget();
            UseByReference(Enumerable.Range(0, SheetFrames).Select(i => (i, $"GOB1#{i}")));
            (GameObject byRef, EncounterActorSpriteBuilder builder) = await BuildAsync(downed: false);

            Assert.IsNotNull(byRef.GetComponent<DirectionalSprite>().Package, "drawn from the package");
            CollectionAssert.AreEqual(want, SheetPixels(byRef), "the referenced frames are the original's pixels");
            CollectionAssert.AreEqual(await SwingAsync(full, fullBuilder), await SwingAsync(byRef, builder), "the same swing");
        });

        [UnityTest]
        public IEnumerator ABrokenReferenceDrawsTheOriginalAndLogsOnce() => UniTask.ToCoroutine(async () => {
            UseByReference(new[] { (9, "GOB1#9999") });
            ExpectedLog.Expect(LogType.Error, new Regex("Creature package '7': .*image 9999 of GOB1"));

            (GameObject first, _) = await BuildAsync(downed: false);
            (GameObject second, _) = await BuildAsync(downed: false);

            Assert.IsNull(first.GetComponent<DirectionalSprite>().Package, "the original is drawn");
            Assert.IsNull(second.GetComponent<DirectionalSprite>().Package, "and for the next actor too");
            Assert.AreEqual(FrameW * 5, first.GetComponent<MeshRenderer>().sharedMaterial.mainTexture.width, "the original's bitmap");
            Assert.IsFalse(_packageNotes.Lines.Exists(l => l.Contains("image 9999 of GOB1")), "logged once, not again for the second actor");
        });

        /// <summary>A by-reference package whose PNG palette is not the game's would draw the game's pens through the
        /// wrong colours (in full colour): refused with one error, and the original is drawn.</summary>
        [UnityTest]
        public IEnumerator AByReferencePackageWithoutTheGamePaletteDrawsTheOriginal() => UniTask.ToCoroutine(async () => {
            _provider.Register("GOB1.BMX", Images("GOB1", SheetFrames, i => (byte)(i + 2)));
            UseByReference(Enumerable.Range(0, SheetFrames).Select(i => (i, $"GOB1#{i}")), gamePalette: false);
            ExpectedLog.Expect(LogType.Error, new Regex("Creature package '7': .*game palette"));

            (GameObject first, _) = await BuildAsync(downed: false);
            (GameObject second, _) = await BuildAsync(downed: false);

            Assert.IsNull(first.GetComponent<DirectionalSprite>().Package, "the original is drawn");
            Assert.IsNull(second.GetComponent<DirectionalSprite>().Package, "and for the next actor too");
            Assert.AreEqual(FrameW * 5, first.GetComponent<MeshRenderer>().sharedMaterial.mainTexture.width, "the original's bitmap");
            Assert.IsFalse(_packageNotes.Lines.Exists(l => l.Contains("game palette")), "logged once, not again for the second actor");
        });

        /// <summary>Composing through a colour set copies the pixels: the ImageSet the original is drawn from is shared
        /// (the provider hands out one instance), so recolouring it would recolour every original creature of the set.</summary>
        [UnityTest]
        public IEnumerator ComposingLeavesTheOriginalGoblinAlone() => UniTask.ToCoroutine(async () => {
            _provider.Register("BNAMES.DAT", new CreatureBitmaps("BNAMES.DAT") {
                Creatures = new List<CreatureSprite> {
                    new() { CreatureId = Goblin, Name = "gob", SpriteKeys = new List<string> { "MOR4_CS2", "MOR5_CS2" } },
                },
            });
            ImageSet mor4 = Images("MOR4", 27, i => (byte)(i + 2));
            _provider.Register("MOR4.BMX", mor4);
            _provider.Register("MOR5.BMX", Images("MOR5", 12));
            var cs2 = new ColorRemapTable("CS2.DAT");
            for (int i = 0; i < ColorRemapTable.Entries; i++) {
                cs2.Lut[i] = (byte)(i + 100);
            }
            _provider.Register("CS2.DAT", cs2);
            byte[][] before = mor4.Images.Select(img => (byte[])img.BitMapData.Clone()).ToArray();
            (GameObject original, _) = await BuildAsync(downed: false);
            Color32[] originalPixels = SheetPixels(original);

            CreaturePackages.Forget();
            UseByReference(Enumerable.Range(0, SheetFrames).Select(i => (i, $"MOR4_CS2#{i}")));
            CreaturePackage package = await CreaturePackages.FindAsync(Goblin, _provider, _parent);
            Assert.AreEqual(102, package.IndexedSheet.Indices[0], "control: frame 0 is MOR4#0 (pen 2) through CS2");

            CreaturePackages.Forget();
            _provider.RegisterMissing($"{Goblin}.CREATURE");
            _ctx.Dispose();
            _ctx = NewContext();
            (GameObject after, _) = await BuildAsync(downed: false);

            Assert.IsNull(after.GetComponent<DirectionalSprite>().Package, "control: drawn as the original");
            for (int i = 0; i < before.Length; i++) {
                CollectionAssert.AreEqual(before[i], mor4.Images[i].BitMapData, $"MOR4#{i} is not recoloured");
            }
            CollectionAssert.AreEqual(originalPixels, SheetPixels(after), "the original goblin draws its own pixels");
        });

        // ---------------------------------------------------------------------------------------------------------

        private WorldEntityRenderContext NewContext() {
            var palette = new Color[256];
            for (int i = 0; i < 256; i++) {
                palette[i] = new Color32((byte)i, (byte)i, (byte)i, 255);
            }
            WorldEntityRenderContext ctx = WorldEntityRenderContext.Create(palette, new WorldRenderProfile());
            ctx.ResourceProvider = _provider;
            return ctx;
        }

        /// <summary>A package with an empty (pen 0) sheet whose frames name original images, as <c>--by-reference</c> writes.</summary>
        private void UseByReference(IEnumerable<(int Frame, string Image)> refs, bool gamePalette = true) {
            string fromOriginal = string.Join(",", refs.Select(r => $"\"f{r.Frame}\":{{\"Image\":\"{r.Image}\",\"At\":[0,0]}}"));
            var palette = new (byte, byte, byte)[256];
            for (int i = 0; i < 256; i++) {
                palette[i] = gamePalette ? ((byte)i, (byte)i, (byte)i) : ((byte)i, (byte)0, (byte)0);
            }
            _provider.Register($"{Goblin}.CREATURE", CreaturePackageReader.Read($"{Goblin}",
                $"{{\"Scale\":1,\"Anchor\":[5,9],\"FromOriginal\":{{{fromOriginal}}}}}", Sheet(),
                new IndexedImage(SheetFrames * FrameW, FrameH, new byte[SheetFrames * FrameW * FrameH], palette)));
        }

        private static Color32[] SheetPixels(GameObject go) =>
            ((Texture2D)go.GetComponent<MeshRenderer>().sharedMaterial.mainTexture).GetPixels32();

        private async UniTask<List<int>> SwingAsync(GameObject go, EncounterActorSpriteBuilder builder) {
            var swing = go.AddComponent<AttackSwing>();
            var seen = new List<int>();
            UniTask play = swing.Play(_ctx, builder.AttackMeshesFor(Goblin), builder.AttackSetFor(Goblin), 0, Extent);
            while (swing.Running) {
                if (swing.CurrentFrame >= 0 && (seen.Count == 0 || seen[^1] != swing.CurrentFrame)) {
                    seen.Add(swing.CurrentFrame);
                }
                await UniTask.Yield();
            }
            await play;
            seen.Add(FrameOnScreen(go));
            return seen;
        }


        /// <summary>A goblin standing before a camera, its picture settled.</summary>
        private async UniTask<GameObject> StandingAsync(string art, bool enhanced) {
            GameOptions.Enhanced = enhanced;
            var camera = new GameObject("camera", typeof(Camera)) { tag = "MainCamera" };
            camera.transform.SetParent(_parent.transform);
            if (art == "indexed") {
                UsePackage();
            } else if (art == "full colour") {
                var sheet = new Texture2D(SheetFrames * FrameW, FrameH, TextureFormat.RGBA32, false);
                _provider.Register($"{Goblin}.CREATURE", CreaturePackageReader.Read($"{Goblin}", Creature, Sheet(), null, sheet.EncodeToPNG()));
                Object.DestroyImmediate(sheet);
            }
            GameObject go;
            // The full-colour sheet's note is the point of that case, not a fault.
            using (ExpectedLog.CaptureAll(new Regex("Creature sheet '7' is drawn in full colour"))) {
                (go, _) = await BuildAsync(downed: false);
            }
            Assert.AreEqual(art != "original", go.GetComponent<DirectionalSprite>().Package != null, "control: drawn from the art asked for");
            await UniTask.DelayFrame(3);
            return go;
        }

        private static Color Flash(GameObject go) {
            var block = new MaterialPropertyBlock();
            go.GetComponent<Renderer>().GetPropertyBlock(block);
            return block.GetColor("_FlashColor");
        }

        private static void AssertSame(Color expected, Color actual) =>
            Assert.That(Vector4.Distance(expected, actual), Is.LessThan(0.01f), $"{expected} vs {actual}");

        private const string Creature = "{\"Scale\":1,\"Anchor\":[5,9]}";

        private void UsePackage(string creature = Creature, System.Func<int, byte> frameIndex = null) {
            var indices = new byte[SheetFrames * FrameW * FrameH];
            for (int i = 0; i < indices.Length; i++) {
                indices[i] = frameIndex?.Invoke(i % (SheetFrames * FrameW) / FrameW) ?? 1;
            }
            var palette = new (byte, byte, byte)[256];
            for (int i = 0; i < 256; i++) {
                palette[i] = ((byte)i, (byte)i, (byte)i);
            }
            _provider.Register($"{Goblin}.CREATURE", CreaturePackageReader.Read($"{Goblin}", creature, Sheet(),
                new IndexedImage(SheetFrames * FrameW, FrameH, indices, palette)));
        }

        private static string Sheet() {
            string frames = string.Join(",", Enumerable.Range(0, SheetFrames).Select(i =>
                $"{{\"filename\":\"f{i}\",\"frame\":{{\"x\":{i * FrameW},\"y\":0,\"w\":{FrameW},\"h\":{FrameH}}},\"trimmed\":false," +
                $"\"spriteSourceSize\":{{\"x\":0,\"y\":0,\"w\":{FrameW},\"h\":{FrameH}}},\"sourceSize\":{{\"w\":{FrameW},\"h\":{FrameH}}},\"duration\":120}}"));
            string tags = string.Join(",", Tags.Select(t =>
                $"{{\"name\":\"{t.Name}\",\"from\":{t.From},\"to\":{t.To},\"direction\":\"{t.Direction}\"}}"));
            return $"{{\"frames\":[{frames}],\"meta\":{{\"image\":\"sheet.png\",\"size\":{{\"w\":{SheetFrames * FrameW},\"h\":{FrameH}}}," +
                   $"\"frameTags\":[{tags}]}}}}";
        }

        private async UniTask<(GameObject, EncounterActorSpriteBuilder)> BuildAsync(bool downed) {
            var builder = new EncounterActorSpriteBuilder(_provider);
            var placed = new[] {
                new EncounterActorPlacement.Placed(0, Goblin, 1000, 2000, 0, roams: false, downed: downed),
            };
            int before = _parent.transform.childCount;
            Assert.AreEqual(1, await builder.BuildAsync(placed, _parent.transform, _ctx, null, _parent, arena: true));
            return (_parent.transform.GetChild(before).gameObject, builder);
        }

        // COMBAT.TBL entry 7: a walk mesh (15 faces, size 128), a downed mesh (12, size 126) and a swing mesh (12, size
        // 130), every frame 10x10 original pixels: the median world size per pixel is the walk's.
        private static ZoneTable Table() {
            var lod = new LodLevel();
            lod.Meshes.Add(Mesh(EncounterActorPose.WalkingFlagsSlot, 0, 15, 128));
            lod.Meshes.Add(Mesh(EncounterActorPose.DownedFlagsSlot, 15, 12, 126));
            lod.Meshes.Add(Mesh(GameData.Resources.Combat.CombatAnimSlot.Swing, 0, 12, 130));
            var entry = new ZoneTableEntry { Index = Goblin, Name = "gob", Dat = new TableDatInfo { Extent = Extent } };
            entry.Dat.Lods.Add(lod);
            var table = new ZoneTable("COMBAT.TBL");
            table.Entries.Add(entry);
            return table;
        }

        private static MeshRecord Mesh(int slot, int first, int count, byte size) {
            var mesh = new MeshRecord { RuntimeFlagsIndex = (byte)slot };
            for (int i = 0; i < count; i++) {
                mesh.MeshFaces.Add(Face(first + i, size));
            }
            return mesh;
        }

        private static SpriteBMeshFace Face(int bitmap, byte size) =>
            new() { BitmapIndex = (ushort)bitmap, SizeScale = size, AnchorX = AnchorX, AnchorY = AnchorY };

        // Original frames at the canonical 5x6 per original pixel.
        private static ImageSet Images(string id, int count, System.Func<int, byte> pen = null) {
            var set = new ImageSet(id);
            for (int i = 0; i < count; i++) {
                var data = new byte[FrameW * 5 * FrameH * 6];
                for (int p = 0; p < data.Length; p++) {
                    data[p] = pen?.Invoke(i) ?? 1;
                }
                set.Images.Add(new BmImage($"{id}#{i}") { Width = FrameW * 5, Height = FrameH * 6, BitMapData = data });
            }
            return set;
        }

        /// <summary>The quad as drawn, in world space (the mesh bounds cover every turn, so read the vertices).</summary>
        private static Bounds DrawnQuad(GameObject go) =>
            GeometryUtility.CalculateBounds(go.GetComponent<MeshFilter>().sharedMesh.vertices, go.transform.localToWorldMatrix);

        /// <summary>Which sheet frame the quad shows, from its UVs (frames sit in one row, 10 pixels apart).</summary>
        private static int FrameOnScreen(GameObject go) {
            Vector2[] uv = go.GetComponent<MeshFilter>().sharedMesh.uv;
            float left = uv.Min(u => u.x);
            return Mathf.RoundToInt(left * SheetFrames * FrameW / FrameW);
        }

        /// <summary>The local point of an axis-aligned quad at <paramref name="uv"/>.</summary>
        private static Vector3 AtUv(Mesh mesh, Vector2 uv) {
            Vector3[] v = mesh.vertices;
            Vector2[] t = mesh.uv;
            float u0 = t.Min(p => p.x), u1 = t.Max(p => p.x), v0 = t.Min(p => p.y), v1 = t.Max(p => p.y);
            float x0 = v.Min(p => p.x), x1 = v.Max(p => p.x), y0 = v.Min(p => p.y), y1 = v.Max(p => p.y);
            return new Vector3(Mathf.Lerp(x0, x1, (uv.x - u0) / (u1 - u0)), Mathf.Lerp(y0, y1, (uv.y - v0) / (v1 - v0)), 0f);
        }
    }
}
