namespace BakAgain.Tests.PlayMode.World {
    using NUnit.Framework;
    using UnityEngine;

    /// <summary>
    /// A flat-coloured face must render as its palette colour. The project is in Linear colour space,
    /// and vertex colours are not converted, so the shader received the sRGB palette bytes as if they
    /// were linear and the output encode brightened them. Measured on walk SAVE621 (chapter 5, zone 5)
    /// at noon: the mine entrance's pen 190 (73,44,24) drew as (146,115,86) (TASK-747).
    /// </summary>
    [Category("Graphics")] // reads what the GPU drew: CI runs these in the job with graphics
    public class ClassicPolygonColourTests {
        [Test]
        public void AFlatFaceRendersItsPaletteColour() {
            Color32 got = Render(new Color32(73, 44, 24, 255), darken: 0f);
            Assert.That(got.r, Is.InRange(71, 75), $"got {got}; {Found}");
            Assert.That(got.g, Is.InRange(42, 46), $"got {got}; {Found}");
            Assert.That(got.b, Is.InRange(22, 26), $"got {got}; {Found}");
        }

        /// <summary>
        /// The original darkens by blending each PALETTE entry toward black (docs/specs/lighting-system.md:58),
        /// i.e. in display space: half darkness is half the palette value. Lerping in linear space left
        /// night scenes far too bright (c492 at 02:34, darkness 0.77: the port's well roof was 1.6x the
        /// original's).
        /// </summary>
        [Test]
        public void DarknessScalesThePaletteValue_NotTheLinearOne() {
            Color32 got = Render(new Color32(73, 44, 24, 255), darken: 0.5f);
            Assert.That(got.r, Is.InRange(34, 39), $"got {got}; {Found}");
            Assert.That(got.g, Is.InRange(20, 24), $"got {got}; {Found}");
            Assert.That(got.b, Is.InRange(10, 14), $"got {got}; {Found}");
        }

        /// <summary>
        /// The overhead map draws each terrain face in its map pen (Z##.DAT's remap), passed raw in
        /// TEXCOORD2. In zone 1 at 09:33 the original's grass read (24,44,20); the port drew
        /// (86,115,79), the same pen sRGB-encoded twice (TASK-749).
        /// </summary>
        [Test]
        public void TheOverheadMapDrawsTerrainInItsPaletteColour() {
            Color32 got = Render(new Color32(24, 44, 20, 255), darken: 0f, shader: "BakAgain/ClassicTerrain",
                mapColor: new Vector4(24 / 255f, 44 / 255f, 20 / 255f, 1f));
            Assert.That(got.r, Is.InRange(22, 26), $"got {got}; {Found}");
            Assert.That(got.g, Is.InRange(42, 46), $"got {got}; {Found}");
            Assert.That(got.b, Is.InRange(18, 22), $"got {got}; {Found}");
        }

        /// <summary>
        /// A slot-textured face (Flags 0x10) is the bitmap alone: the original's drawTexturedPolygon has
        /// no tint, and on such a face VgaColor is the slot index, not a pen. The port multiplied the
        /// bitmap by palette[slot index]: chests on c597n at noon drew (3,2,1)..(19,9,2) where the
        /// original shows (69,44,28)..(93,56,40) (TASK-750).
        /// </summary>
        [Test]
        public void ASlotTexturedFaceDrawsItsBitmapUntinted() {
            Color32 got = Render(new Color32(60, 44, 36, 255), darken: 0f, shader: "BakAgain/ClassicTexturedPolygon",
                texel: new Color32(93, 56, 40, 255));
            Assert.That(got.r, Is.InRange(91, 95), $"got {got}; {Found}");
            Assert.That(got.g, Is.InRange(54, 58), $"got {got}; {Found}");
            Assert.That(got.b, Is.InRange(38, 42), $"got {got}; {Found}");
        }

        /// <summary>
        /// Night darkens the fog too: the original darkens the whole palette, so a far face blended
        /// toward the fog pen is darkened like everything else. The port mixed fog in AFTER the
        /// darkness, so distant terrain glowed in the undarkened fog colour at night (TASK-761:
        /// c781 at 22:00, darkness 0.77, fog (77,65,56)).
        /// </summary>
        [Test]
        public void FarFogIsDarkenedAtNight() {
            bool fog = RenderSettings.fog; FogMode mode = RenderSettings.fogMode; Color fc = RenderSettings.fogColor;
            float fs = RenderSettings.fogStartDistance, fe = RenderSettings.fogEndDistance;
            try {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = new Color32(80, 60, 40, 255);
                RenderSettings.fogStartDistance = 0.001f;
                RenderSettings.fogEndDistance = 0.002f;
                Color32 got = Render(new Color32(200, 200, 200, 255), darken: 0.5f, perspective: true);
                Assert.That(got.r, Is.InRange(37, 43), $"got {got}; {Found}");
                Assert.That(got.g, Is.InRange(27, 33), $"got {got}; {Found}");
                Assert.That(got.b, Is.InRange(17, 23), $"got {got}; {Found}");
            } finally {
                RenderSettings.fog = fog; RenderSettings.fogMode = mode; RenderSettings.fogColor = fc;
                RenderSettings.fogStartDistance = fs; RenderSettings.fogEndDistance = fe;
            }
        }

        /// <summary>
        /// A sprite at the camera is faded out (TASK-746, owner: fade rather than the original's hard
        /// cull); one at the original's 1500-unit threshold or beyond is drawn whole.
        /// </summary>
        [Test]
        public void ASpriteAtTheCameraIsFadedOut_ButOneAtTheThresholdIsWhole() {
            BakAgain.World.Rendering.WorldRenderProfile.ApplySpriteNearFade();
            Color32 near = Render(new Color32(0, 0, 0, 255), darken: 0f, shader: "BakAgain/ClassicSprite",
                texel: new Color32(200, 100, 50, 255), perspective: true, distance: 5f);
            Color32 far = Render(new Color32(0, 0, 0, 255), darken: 0f, shader: "BakAgain/ClassicSprite",
                texel: new Color32(200, 100, 50, 255), perspective: true, distance: 16f);
            Assert.That(near.r, Is.LessThan(10), $"near {near}");
            Assert.That(far.r, Is.GreaterThan(150), $"far {far}");
        }

        /// <summary>
        /// Enhanced Lighting's sun tint (spec 2026-10-15) shifts a colour's hue but keeps its brightness,
        /// so the original's darkening stays the brightness rule: a warm tint on mid grey comes out warm
        /// at the same luminance (display space, where ApplyBakLighting works).
        /// </summary>
        [Test]
        public void ASunTintShiftsHueButKeepsLuminance() {
            var warm = new Color(1.3f, 0.95f, 0.6f);
            float l = (0.2126f * warm.r) + (0.7152f * warm.g) + (0.0722f * warm.b);
            // The grade is Enhanced code: only the Enhanced twin compiles it.
            Color32 plain = Render(new Color32(128, 128, 128, 255), darken: 0f, shader: "BakAgain/EnhancedPolygon");
            Color32 tinted = Render(new Color32(128, 128, 128, 255), darken: 0f, shader: "BakAgain/EnhancedPolygon",
                sunTint: new Vector4(warm.r / l, warm.g / l, warm.b / l, 1f));
            Color32 classic = Render(new Color32(128, 128, 128, 255), darken: 0f,
                sunTint: new Vector4(warm.r / l, warm.g / l, warm.b / l, 1f));
            Assert.AreEqual(plain, classic, "ClassicPolygon has no grade to apply");
            static float Luma(Color32 c) => (0.2126f * c.r) + (0.7152f * c.g) + (0.0722f * c.b);
            Assert.That(Luma(tinted), Is.EqualTo(Luma(plain)).Within(2f), $"plain {plain} tinted {tinted}");
            Assert.That(tinted.r, Is.GreaterThan(plain.r + 20), $"warmer: {tinted}");
            Assert.That(tinted.b, Is.LessThan(plain.b - 20), $"warmer: {tinted}");
        }

        /// <summary>
        /// A dungeon wall can stand inside the board's outer row, and its beams covered the creature there. In an
        /// Enhanced fight the room is drawn behind whatever is on the board (TASK-1353).
        /// </summary>
        [TestCase("BakAgain/ClassicPolygon")]
        [TestCase("BakAgain/ClassicTexturedPolygon")]
        [TestCase("BakAgain/ClassicTerrain")]
        public void InAFightTheRoomIsBehindACreatureOnTheBoard(string room) {
            var wall = GameObject.CreatePrimitive(PrimitiveType.Quad);
            wall.transform.position = new Vector3(1000, 1000, 16);
            wall.transform.localScale = Vector3.one * 4;
            wall.GetComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find(room));
            Color32 Creature() => Render(new Color32(0, 0, 0, 255), darken: 0f, shader: "BakAgain/ClassicSprite",
                texel: new Color32(200, 0, 0, 255), perspective: true, distance: 18f);
            static bool Seen(Color32 c) => c.r > 150 && c.g < 30;
            try {
                BakAgain.World.Encounters.ArenaOrbitCamera.EndCutAway();
                Assert.IsFalse(Seen(Creature()), "on the map the wall covers it");
                Shader.SetGlobalVector("_ArenaCutBoard", new Vector4(1000, 17, 4, 3.5f));
                Shader.SetGlobalVector("_ArenaCutAxis", new Vector4(1, 0, 999, 1));
                Assert.IsTrue(Seen(Creature()), $"in the fight it does not; {Found}");
                Shader.SetGlobalVector("_ArenaCutBoard", new Vector4(1000, 13, 4, 3.5f));
                Assert.IsFalse(Seen(Creature()), "a sprite off the board stays behind the wall");
            } finally {
                BakAgain.World.Encounters.ArenaOrbitCamera.EndCutAway();
                Object.DestroyImmediate(wall);
            }
        }

        /// <summary>The global state the last <see cref="Render"/> found before it set its own.</summary>
        private static string Found = string.Empty;

        private static Color32 Render(Color32 c, float darken, string shader = "BakAgain/ClassicPolygon",
            Vector4? mapColor = null, Color32? texel = null, bool perspective = false, float distance = 5f,
            Vector4? sunTint = null) {
            var go = new GameObject("quad");
            var camGo = new GameObject("cam");
            var rt = new RenderTexture(8, 8, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try {
                var mesh = new Mesh {
                    vertices = new[] { new Vector3(-1, -1, 0), new Vector3(-1, 1, 0), new Vector3(1, 1, 0), new Vector3(1, -1, 0) },
                    triangles = new[] { 0, 1, 2, 0, 2, 3 },
                    normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back },
                };
                // Globals outlive Play Mode and other tests: set every one the shaders read, and keep
                // what was there for the failure message (TASK-874: the first render of a run, and
                // only that one, once read black — the finally below clears _MapMode after it).
                Found = $"found _MapMode={Shader.GetGlobalFloat("_MapMode")} _BakLightDarken={Shader.GetGlobalVector("_BakLightDarken")} fog={RenderSettings.fog}";
                Shader.SetGlobalVector("_BakLightDarken", new Vector4(0, 0, 0, darken));
                Shader.SetGlobalVector("_BakSunTint", sunTint ?? Vector4.zero);
                Shader.SetGlobalVector("_BakShadeTint", sunTint is Vector4 st ? new Vector4(st.x, st.y, st.z, 1f) : Vector4.zero);
                mesh.colors32 = new[] { c, c, c, c };
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                Shader.SetGlobalFloat("_MapMode", mapColor.HasValue ? 1f : 0f);
                if (mapColor is Vector4 mc) {
                    mesh.SetUVs(2, new System.Collections.Generic.List<Vector4> { mc, mc, mc, mc });
                }
                var material = new Material(Shader.Find(shader));
                if (texel is Color32 t) {
                    var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                    tex.SetPixel(0, 0, t);
                    tex.Apply();
                    material.SetTexture("_MainTex", tex);
                    mesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
                }
                go.AddComponent<MeshRenderer>().sharedMaterial = material;
                go.transform.position = new Vector3(1000, 1000, distance);

                var cam = camGo.AddComponent<Camera>();
                camGo.transform.position = new Vector3(1000, 1000, 0);
                cam.orthographic = !perspective;
                cam.fieldOfView = 30f;
                cam.orthographicSize = 0.5f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture.active = rt;
                var read = new Texture2D(8, 8, TextureFormat.RGBA32, false);
                read.ReadPixels(new Rect(0, 0, 8, 8), 0, 0);
                RenderTexture.active = null;
                return read.GetPixel(4, 4);
            } finally {
                Shader.SetGlobalVector("_BakLightDarken", Vector4.zero);
                Shader.SetGlobalVector("_BakSunTint", Vector4.zero);
                Shader.SetGlobalVector("_BakShadeTint", Vector4.zero);
                Shader.SetGlobalFloat("_MapMode", 0f);
                RenderTexture.active = null;
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(camGo);
                rt.Release();
            }
        }
    }
}
