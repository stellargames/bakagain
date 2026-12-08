namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using System.Linq;
    using BakAgain.Core.States.Debug;
    using BakAgain.Tests.TestSupport;
    using BakAgain.UI.InputCore;
    using BakAgain.World.Encounters;
    using Cysharp.Threading.Tasks;
    using NUnit.Framework;
    using TMPro;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    /// <summary>
    /// TASK-1210: the creature viewer draws a shipped creature through the arena's builder, and every
    /// animation and effect button runs on it without a log line.
    /// </summary>
    [RequiresShippedGameData]
    [CheckExpectedLog]
    public class CreatureViewerTests {
        private Camera[] _cameras;

        // A hand-edited sheet name with a stray space must not throw out of the viewer's tick (TASK-1233).
        [TestCase("GOR 50", "gor50")]
        [TestCase("GOR 50 tween", "gor50t")]
        [TestCase(" GOR 50", "gor50")]
        [TestCase("GOR  50 tween", "gor50t")]
        [TestCase("MOR2 22", "mor2_22")]
        [TestCase("idle", "idle")]
        public void FrameNamesShortenWithStraySpaces(string name, string expected) =>
            Assert.AreEqual(expected, CreatureViewerState.Short(name));

        [TearDown]
        public void TearDown() {
            Time.timeScale = 1f;
            foreach (string name in new[] { "CreatureViewerRoot", "CreatureViewerCamera", "CreatureViewerUI" }) {
                if (GameObject.Find(name) is { } go) {
                    Object.Destroy(go);
                }
            }
            foreach (Camera c in _cameras ?? new Camera[0]) {
                if (c != null) {
                    c.enabled = true;
                }
            }
        }

        [UnityTest]
        public IEnumerator EveryButton_RunsOnAShippedCreature() => UniTask.ToCoroutine(async () => {
            _cameras = Camera.allCameras;
            var scope = Object.FindAnyObjectByType<VContainer.Unity.LifetimeScope>();
            Assert.IsNotNull(scope, "the test scene's container");
            var viewer = (CreatureViewerState)scope.Container.Resolve(typeof(CreatureViewerState));
            await viewer.RunAsync();

            Transform root = GameObject.Find("CreatureViewerRoot").transform;
            Assert.IsNotNull(root.GetComponentInChildren<DirectionalSprite>(), "a creature is drawn");
            StringAssert.Contains("(1/", Title(), "the first creature of the list");

            Click("Next >");
            await UniTask.DelayFrame(5);
            StringAssert.Contains("(2/", Title(), "Next moves down the list");

            foreach (string button in new[] { "Turn left", "Walk", "Idle", "Hit 1", "Hit 4", "Hit off", "Flash", "Flash off",
                         "Sparks", "Knockback", "Halo", "Bolts", "Linger off", "Classic/Enhanced", "Classic/Enhanced" }) {
                Click(button);
                await UniTask.DelayFrame(3);
            }
            // Let the spell effects end before a rebuild pulls the sprite out from under them.
            float until = Time.realtimeSinceStartup + 10f;
            while (SpellVfx.Draining > 0 && Time.realtimeSinceStartup < until) {
                await UniTask.Yield();
            }
            // An attack loops, so Play/Pause and Step have something to act on (a swing played once held its last
            // picture and froze the idle too).
            Click("Swing");
            Assert.That(await PicturesOver(root, 3f), Is.GreaterThan(1), "the swing keeps playing");
            Click("Play/Pause");
            await UniTask.DelayFrame(3);
            Assert.AreEqual(1, await PicturesOver(root, 1f), "paused, it holds one picture");
            Mesh before = Shown(root);
            Click("Step >");
            await UniTask.DelayFrame(5);
            Assert.AreNotSame(before, Shown(root), "Step shows the next picture");
            Click("Play/Pause");

            Click("Death");
            await UniTask.DelayFrame(10);
            Assert.That(await PicturesOver(root, 3f), Is.GreaterThan(1), "Death loops the fall");
            // Grid mode (TASK-1212): every animation row, each facing once (a mirrored repeat left out), the swings playing.
            Click("Grid on/off");
            until = Time.realtimeSinceStartup + 20f;
            while (GameObject.Find("CreatureViewerGrid") == null || !Title().Contains("grid")) {
                Assert.Less(Time.realtimeSinceStartup, until, "the grid is built");
                await UniTask.Yield();
            }
            await UniTask.DelayFrame(2);   // the dropped mirrors are destroyed at the end of a frame
            Transform grid = GameObject.Find("CreatureViewerGrid").transform;
            int idles = grid.Cast<Transform>().Count(c => c.name.StartsWith("Idle "));
            Assert.That(idles, Is.InRange(3, 7), "the idle row: its distinct facings, the mirrored repeats left out");
            Assert.That(grid.childCount, Is.GreaterThanOrEqualTo(3 * 3), "idle, walk and death at least");
            // Every attack and death cell loops its own run: each shows more than one picture within a few seconds.
            var seen = new System.Collections.Generic.Dictionary<Transform, System.Collections.Generic.HashSet<Mesh>>();
            until = Time.realtimeSinceStartup + 4f;
            while (Time.realtimeSinceStartup < until) {
                foreach (Transform cell in grid) {
                    if (!cell.name.StartsWith("Idle") && !cell.name.StartsWith("Walk") && cell.childCount > 0) {
                        if (!seen.TryGetValue(cell, out var meshes)) {
                            seen[cell] = meshes = new System.Collections.Generic.HashSet<Mesh>();
                        }
                        meshes.Add(cell.GetChild(0).GetComponent<MeshFilter>().sharedMesh);
                    }
                }
                await UniTask.Yield();
            }
            Assert.That(seen.Count, Is.GreaterThanOrEqualTo(3), "the death row at least");
            foreach (var cell in seen) {
                Assert.That(cell.Value.Count, Is.GreaterThan(1), $"'{cell.Key.name}' plays its run");
            }
            // Every cell names the picture it shows, so a bad frame can be reported exactly.
            TMP_Text tag = GameObject.Find("Swing 0Button").GetComponentInChildren<TMP_Text>();
            StringAssert.IsMatch(@"^[0-9a-z]+_?\d+t?$|^(bmp|gait) \d+$", tag.text, "the cell's frame name");
            // A step pauses by itself (no Play/Pause first), and steps back as well as on.
            Click("Step >");
            await UniTask.DelayFrame(5);
            string at = tag.text;
            Click("< Step");
            await UniTask.DelayFrame(5);
            Assert.AreNotEqual(at, tag.text, "< Step shows the picture before");
            Click("Step >");
            await UniTask.DelayFrame(5);
            Assert.AreEqual(at, tag.text, "Step > comes back to it");
            await UniTask.Delay(1000, ignoreTimeScale: true);
            Assert.AreEqual(at, tag.text, "a step paused the grid");
            // The left arrow is < Step.
            IModelDebugInput keys = InputDriver.ModelDebug;
            var fake = new FakeModelDebugInput { StepBack = true };
            InputDriver.ModelDebug = fake;
            try {
                await UniTask.DelayFrame(1);
                fake.StepBack = false;
                await UniTask.DelayFrame(5);
            } finally {
                InputDriver.ModelDebug = keys;
            }
            Assert.AreNotEqual(at, tag.text, "the left arrow steps back");
            Click("Play/Pause");
            // Clicking a cell opens that animation in that facing in the single view.
            Click("Swing 0");
            await UniTask.DelayFrame(10);
            Assert.IsNull(GameObject.Find("CreatureViewerGrid"), "the single view");
            Assert.That(await PicturesOver(root, 3f), Is.GreaterThan(1), "it opens swinging, looping");
            StringAssert.StartsWith("Swing", Readout());
            StringAssert.Contains("facing 0", Readout());
            StringAssert.IsMatch(@"frame ([0-9a-z]+_?\d+t?|bmp \d+|gait \d+)\n", Readout(), "the single view names its frame");
            Assert.IsNull(GameObject.Find("Idle 0Button"), "the grid's cell buttons are gone");
        });

        private static string Title() =>
            GameObject.Find("CreatureViewerUI").GetComponentsInChildren<TextMeshProUGUI>()[0].text;

        private static Mesh Shown(Transform root) => root.GetComponentInChildren<DirectionalSprite>().GetComponent<MeshFilter>().sharedMesh;

        /// <summary>How many different pictures the single view's sprite shows over <paramref name="seconds"/>.</summary>
        private static async UniTask<int> PicturesOver(Transform root, float seconds) {
            var seen = new System.Collections.Generic.HashSet<Mesh>();
            float until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) {
                if (root.GetComponentInChildren<DirectionalSprite>() != null) {
                    seen.Add(Shown(root));
                }
                await UniTask.Yield();
            }
            return seen.Count;
        }

        private static string Readout() =>
            GameObject.Find("CreatureViewerUI").GetComponentsInChildren<TextMeshProUGUI>()[1].text;

        private static void Click(string label) {
            Button button = GameObject.Find("CreatureViewerUI").GetComponentsInChildren<Button>()
                .FirstOrDefault(b => b.name == label + "Button");
            Assert.IsNotNull(button, $"a '{label}' button");
            button.onClick.Invoke();
        }
    }
}
