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
            Click("Swing");
            float until = Time.realtimeSinceStartup + 10f;
            await UniTask.DelayFrame(2);
            while (root.GetComponentInChildren<AttackSwing>() is { Running: true } && Time.realtimeSinceStartup < until) {
                await UniTask.Yield();
            }
            Assert.Less(Time.realtimeSinceStartup, until, "the swing ends");

            Click("Death");
            await UniTask.DelayFrame(10);
            Assert.IsNotNull(root.GetComponentInChildren<DeathCollapse>(), "Death plays the collapse on a body");
            // Let the spell effects end before teardown pulls the sprites out from under them.
            until = Time.realtimeSinceStartup + 10f;
            while (SpellVfx.Draining > 0 && Time.realtimeSinceStartup < until) {
                await UniTask.Yield();
            }
        });

        private static string Title() =>
            GameObject.Find("CreatureViewerUI").GetComponentsInChildren<TextMeshProUGUI>()[0].text;

        private static void Click(string label) {
            Button button = GameObject.Find("CreatureViewerUI").GetComponentsInChildren<Button>()
                .FirstOrDefault(b => b.name == label + "Button");
            Assert.IsNotNull(button, $"a '{label}' button");
            button.onClick.Invoke();
        }
    }
}
