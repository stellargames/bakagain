namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using System.Linq;
    using BakAgain.Tests.Editor.World.Hotspots;
    using BakAgain.World.Encounters;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>The enhanced board's marks and foe plates (TASK-972): drawn in Enhanced combat, absent in Classic.</summary>
    public class EnhancedBoardMarksPlayTests {
        private bool _enhanced, _combatOn;
        private GameObject _root;

        [SetUp]
        public void Remember() {
            _enhanced = BakAgain.Core.GameOptions.Enhanced;
            _combatOn = BakAgain.Core.GameOptions.GetFeature(BakAgain.Core.EnhancedFeature.Combat);
            BakAgain.Core.GameOptions.Enhanced = true;
        }

        [TearDown]
        public void Restore() {
            BakAgain.Core.GameOptions.Enhanced = _enhanced;
            BakAgain.Core.GameOptions.SetFeature(BakAgain.Core.EnhancedFeature.Combat, _combatOn);
            if (_root != null) { Object.DestroyImmediate(_root); }
        }

        private BakAgain.World.WorldRuntime NewWorld(bool combat) {
            BakAgain.Core.GameOptions.SetFeature(BakAgain.Core.EnhancedFeature.Combat, combat);
            return new BakAgain.World.WorldRuntime(null,
                new BakAgain.Core.GameSession { PositionX = 50000, PositionY = 60000 }, null, null, null, null, null);
        }

        // The reach squares lighten dark ground and darken bright ground (snow); the crossover is unchanged.
        [TestCase(false)]
        [TestCase(true)]
        public void AReachSquareLightensDarkGroundAndDarkensSnow(bool linear) {
            (float m, float bend) = ArenaBoardMarks.ReachBlend(1.3f, 0.73f, linear);
            float Net(float seen) {
                float d = linear ? Mathf.Pow(seen, 2.2f) : seen;
                float d1 = Mathf.Min(m * d, linear ? float.MaxValue : 1f);
                float o = d1 * (1f + bend - d1);
                return linear ? Mathf.Pow(o, 1f / 2.2f) / seen : o / seen;
            }
            Assert.That(Net(0.02f), Is.EqualTo(1.3f).Within(0.02f), "dark ground: the layout's lightening");
            Assert.That(Net(0.35f), Is.GreaterThan(1.1f), "grass and road stay lighter");
            Assert.That(Net(0.73f), Is.EqualTo(1f).Within(0.01f), "the crossover");
            Assert.That(Net(0.9f), Is.LessThan(0.95f), "snow is darker");
        }

        [Test]
        public void ClassicCombatDrawsNoMarksAndNoPlates() {
            _root = new GameObject("arena");
            Assert.IsNull(NewWorld(combat: false).AttachBoardMarks(_root));
            Assert.IsNull(_root.GetComponent<ArenaBoardMarks>());
        }

        [UnityTest]
        public IEnumerator EnhancedCombatDrawsTheReachThrustMarksAndTheFoePlate() {
            var (service, acting) = EnhancedBoardMarksTests.PartyTurn();
            service.Combat.Grid.SetOccupied(acting.X, acting.Y, false);
            acting.X = 4; acting.Y = 4; acting.Speed = 5;
            service.Combat.Grid.SetOccupied(4, 4, true);
            var foe = service.Combat.Encounter.Enemies[0];
            service.Combat.Grid.SetOccupied(foe.X, foe.Y, false);
            foe.X = 5; foe.Y = 4;
            service.Combat.Grid.SetOccupied(5, 4, true);
            service.CursorCell = (5, 4);

            _root = new GameObject("arena");
            var marker = new GameObject("foe");
            marker.transform.SetParent(_root.transform, false);
            marker.AddComponent<ArenaCombatant>().RosterSlot = 0;
            var quad = new Mesh();
            quad.SetVertices(new[] { new Vector3(-1, 0, 0), new Vector3(-1, 2, 0), new Vector3(1, 2, 0), new Vector3(1, 0, 0) });
            quad.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            marker.AddComponent<MeshFilter>().sharedMesh = quad;

            var marks = _root.AddComponent<ArenaBoardMarks>();
            marks.Bind(() => service.EnhancedBoardShapes(128f / 300f), service.EnhancedFoePlates, service.EnhancedBoardInputs,
                new GameData.Resources.Layout.EnhancedCombatLayout(), 3f);
            yield return null;

            int rebuilds = marks.Rebuilds;
            for (int frame = 0; frame < 5; frame++) {
                yield return null;
            }
            Assert.AreEqual(rebuilds, marks.Rebuilds, "unchanged inputs: no rebuild frame after frame (I-2)");

            var kinds = marks.DrawnKinds().ToList();
            CollectionAssert.IsSubsetOf(new[] { "ReachFill", "Actor", "ThrustMark", "SwingMark", "Target", "Path" }.Take(5), kinds);
            GameObject plate = marks.PlateOf(0);
            Assert.IsNotNull(plate, "the living foe has a plate");
            Assert.AreEqual("A", plate.transform.Find("Letter").GetComponent<TextMesh>().text);
            Assert.IsNull(plate.transform.Find("Swords"), "no sword marks: more clutter than use (owner, 2026-10-29)");

            service.Combat.Knowledge.AddSeen(0, 6);
            yield return null;
            Assert.IsNull(marks.PlateOf(0).transform.Find("Seen"), "no damage-seen line on the board (owner, 2026-11-01)");

            // Owner, 2026-11-01: the letters distracted. One shows only while the cursor is on its foe.
            service.CursorCell = (0, 0);
            yield return null;
            Assert.IsNull(marks.PlateOf(0), "the cursor left the foe: no letter");
        }

        // Owner, 2026-10-29: the cell marks were filled squares that dominated the board and hid the
        // combatants' feet; they are frames now, the middle of every cell left open.
        [UnityTest]
        public IEnumerator TheCellMarksAreFrames_TheMiddleOfEachCellStaysOpen() {
            var (service, acting) = EnhancedBoardMarksTests.PartyTurn();
            service.Combat.Grid.SetOccupied(acting.X, acting.Y, false);
            acting.X = 4; acting.Y = 4; acting.Speed = 5;
            service.Combat.Grid.SetOccupied(4, 4, true);
            var foe = service.Combat.Encounter.Enemies[0];
            service.Combat.Grid.SetOccupied(foe.X, foe.Y, false);
            foe.X = 5; foe.Y = 4;
            service.Combat.Grid.SetOccupied(5, 4, true);
            service.CursorCell = (5, 4);
            _root = new GameObject("arena");
            var marks = _root.AddComponent<ArenaBoardMarks>();
            marks.Bind(() => service.EnhancedBoardShapes(128f / 300f), service.EnhancedFoePlates, service.EnhancedBoardInputs,
                new GameData.Resources.Layout.EnhancedCombatLayout(), 3f);
            yield return null;

            var cells = new System.Collections.Generic.List<(string Kind, (int, int) Cell)> {
                ("Actor", (4, 4)), ("ThrustMark", (5, 4)), ("SwingMark", (5, 4)), ("Target", (5, 4)) };
            foreach ((int, int) r in service.EnhancedBoardMarks().Reach.Take(6)) {
                cells.Add(("ReachFill", r));
            }
            foreach ((string kind, (int col, int row)) in cells) {
                Transform t = _root.transform.Find(kind);
                Assert.IsNotNull(t, $"{kind} is drawn");
                Mesh mesh = t.GetComponent<MeshFilter>().sharedMesh;
                Assert.Greater(mesh.triangles.Length, 0, kind);
                Vector3 centre = service.CellCentreWorld(col, row).Value;
                Assert.IsFalse(Covers(mesh, t, centre), $"{kind} on ({col},{row}): the middle of the cell is open");
            }
        }

        private static bool Covers(Mesh mesh, Transform t, Vector3 world) {
            Vector3[] v = mesh.vertices;
            int[] tri = mesh.triangles;
            var p = new Vector2(world.x, world.z);
            for (int i = 0; i < tri.Length; i += 3) {
                Vector3 a = t.TransformPoint(v[tri[i]]), b = t.TransformPoint(v[tri[i + 1]]), c = t.TransformPoint(v[tri[i + 2]]);
                float d1 = Side(p, a, b), d2 = Side(p, b, c), d3 = Side(p, c, a);
                bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
                if (!(neg && pos)) {
                    return true;
                }
            }
            return false;
        }

        private static float Side(Vector2 p, Vector3 a, Vector3 b) => (p.x - b.x) * (a.z - b.z) - (a.x - b.x) * (p.y - b.z);

        [UnityTest]
        public IEnumerator APlateFacesTheCameraItIsGiven_NotCameraMain() {
            var (service, _) = EnhancedBoardMarksTests.PartyTurn();
            var foe = service.Combat.Encounter.Enemies[0];
            service.CursorCell = (foe.X, foe.Y);   // a letter shows only under the cursor
            _root = new GameObject("arena");
            var marker = new GameObject("foe");
            marker.transform.SetParent(_root.transform, false);
            marker.AddComponent<ArenaCombatant>().RosterSlot = 0;
            var quad = new Mesh();
            quad.SetVertices(new[] { new Vector3(-1, 0, 0), new Vector3(-1, 2, 0), new Vector3(1, 2, 0), new Vector3(1, 0, 0) });
            quad.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            marker.AddComponent<MeshFilter>().sharedMesh = quad;
            var camGo = new GameObject("WorldCamera");   // untagged, as the game's own: Camera.main never finds it
            try {
                Camera cam = camGo.AddComponent<Camera>();
                cam.transform.rotation = Quaternion.Euler(40f, 180f, 0f);
                var marks = _root.AddComponent<ArenaBoardMarks>();
                marks.Bind(() => service.EnhancedBoardShapes(128f / 300f), service.EnhancedFoePlates, service.EnhancedBoardInputs,
                    new GameData.Resources.Layout.EnhancedCombatLayout(), 3f, () => cam);
                yield return null;
                yield return null;
                GameObject plate = marks.PlateOf(0);
                Assert.IsNotNull(plate);
                Assert.AreEqual(1f, Vector3.Dot(plate.transform.forward, cam.transform.forward), 1e-3f,
                    "the plate turns with the world camera, so its letter reads the right way round");
            } finally {
                Object.Destroy(camGo);
            }
        }

        // Owner, 2026-11-01: the walk is marked with discs, not squares. Every vertex but a disc's centre lies
        // one radius from it, and the end disc is twice the size of the others.
        [UnityTest]
        public IEnumerator ThePathIsMarkedWithDiscs_TheLastOneBigger() {
            var layout = new GameData.Resources.Layout.EnhancedCombatLayout();
            var path = new[] { (0L, 0L), (300L, 0L) };
            _root = new GameObject("arena");
            var marks = _root.AddComponent<ArenaBoardMarks>();
            marks.Bind(() => new System.Collections.Generic.List<BakAgain.World.Hotspots.HotspotService.BoardShape> {
                new BakAgain.World.Hotspots.HotspotService.BoardShape(ArenaOverlayKind.Path, path) },
                () => null, () => 1, layout, 3f);
            yield return null;
            yield return null;
            Mesh mesh = _root.transform.Find("Path").GetComponent<MeshFilter>().sharedMesh;
            Vector3[] v = mesh.vertices;
            const int perDisc = 17;   // the centre and 16 round it
            Assert.AreEqual(0, v.Length % perDisc, "whole discs only");
            var radii = new System.Collections.Generic.List<float>();
            for (int d = 0; d < v.Length; d += perDisc) {
                float r = Vector3.Distance(v[d], v[d + 1]);
                for (int k = 2; k < perDisc; k++) {
                    Assert.AreEqual(r, Vector3.Distance(v[d], v[d + k]), r * 0.01f, "round: every rim vertex one radius out");
                }
                radii.Add(r);
            }
            Assert.Greater(radii.Count, 2, "dots along the step, and the end");
            Assert.AreEqual(radii[0] * 2f, radii[^1], radii[0] * 0.01f, "the end disc is twice the others");
        }

        [UnityTest]
        public IEnumerator APathWithTheSameLengthAndStartButAnotherEndRedraws_AndRefreshesDoNotLeak() {
            var paths = new System.Collections.Generic.List<(long X, long Y)[]> {
                new[] { (0L, 0L), (300L, 0L), (600L, 0L) },
            };
            _root = new GameObject("arena");
            var marks = _root.AddComponent<ArenaBoardMarks>();
            for (int round = 0; round < 3; round++) {
                marks.Bind(() => new System.Collections.Generic.List<BakAgain.World.Hotspots.HotspotService.BoardShape> {
                    new BakAgain.World.Hotspots.HotspotService.BoardShape(ArenaOverlayKind.Path, paths[0]) },
                    () => null, () => paths[0].GetHashCode(), new GameData.Resources.Layout.EnhancedCombatLayout(), 3f);
                yield return null;
            }
            yield return null;
            int meshes = Resources.FindObjectsOfTypeAll<Mesh>().Length;
            int materials = Resources.FindObjectsOfTypeAll<Material>().Length;
            Mesh first = _root.GetComponentInChildren<MeshFilter>().sharedMesh;

            for (int round = 0; round < 6; round++) {
                paths[0] = new[] { (0L, 0L), (300L, 0L), (600L, round % 2 == 0 ? 300L : 0L) };
                yield return null;
                yield return null;
                Mesh now = _root.GetComponentInChildren<MeshFilter>().sharedMesh;
                Assert.AreNotSame(first, now, "a different end redraws");
                first = now;
            }
            for (int round = 0; round < 3; round++) {
                marks.Bind(() => null, () => null, () => 0, new GameData.Resources.Layout.EnhancedCombatLayout(), 3f);
                yield return null;
            }
            yield return null;
            Assert.LessOrEqual(Resources.FindObjectsOfTypeAll<Mesh>().Length, meshes, "no meshes accumulate");
            Assert.LessOrEqual(Resources.FindObjectsOfTypeAll<Material>().Length, materials, "no materials accumulate");
        }
    }
}
