namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using System.Linq;
    using BakAgain.Core.States.Debug;
    using BakAgain.Tests.TestSupport;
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
            Click("Swing");
            until = Time.realtimeSinceStartup + 10f;
            await UniTask.DelayFrame(2);
            while (root.GetComponentInChildren<AttackSwing>() is { Running: true } && Time.realtimeSinceStartup < until) {
                await UniTask.Yield();
            }
            Assert.Less(Time.realtimeSinceStartup, until, "the swing ends");

            Click("Death");
            await UniTask.DelayFrame(10);
            Assert.IsNotNull(root.GetComponentInChildren<DeathCollapse>(), "Death plays the collapse on a body");
            // Grid mode (TASK-1212): every animation row in all 8 facings, the swings playing.
            Click("Grid on/off");
            until = Time.realtimeSinceStartup + 20f;
            while (GameObject.Find("CreatureViewerGrid") == null || !Title().Contains("grid")) {
                Assert.Less(Time.realtimeSinceStartup, until, "the grid is built");
                await UniTask.Yield();
            }
            Transform grid = GameObject.Find("CreatureViewerGrid").transform;
            Assert.That(grid.childCount, Is.GreaterThanOrEqualTo(3 * 8), "idle, walk and death at least, in 8 facings");
            Assert.AreEqual(0, grid.childCount % 8, "every row has all 8 facings");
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
            Assert.That(seen.Count, Is.GreaterThanOrEqualTo(8), "the death row at least");
            foreach (var cell in seen) {
                Assert.That(cell.Value.Count, Is.GreaterThan(1), $"'{cell.Key.name}' plays its run");
            }
            // Clicking a cell opens that animation in that facing in the single view.
            Click("Swing 3");
            until = Time.realtimeSinceStartup + 10f;
            while (GameObject.Find("CreatureViewerGrid") != null || root.GetComponentInChildren<AttackSwing>() == null) {
                Assert.Less(Time.realtimeSinceStartup, until, "the single view opens swinging");
                await UniTask.Yield();
            }
            StringAssert.StartsWith("Swing", Readout());
            StringAssert.Contains("facing 3", Readout());
            Assert.IsNull(GameObject.Find("Idle 0Button"), "the grid's cell buttons are gone");
        });

        private static string Title() =>
            GameObject.Find("CreatureViewerUI").GetComponentsInChildren<TextMeshProUGUI>()[0].text;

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
