namespace BakAgain.Tests.PlayMode.World {
    using System.Collections.Generic;
    using System.Reflection;
    using System.Runtime.Serialization;
    using BakAgain.World;
    using BakAgain.World.Encounters;
    using NUnit.Framework;
    using UnityEngine.TestTools;
    using UnityEngine;

    /// <summary>
    /// A struck target's hit tint waits for the shot to land. The original applies the hit after
    /// Combat_AnimateProjectileToTarget (resolveRangedAttack @0x66114); the port painted the held tint when the
    /// shooter's pose ended, so a flaming quarrel lit its target while still in the air (TASK-1227,
    /// forum p155).
    /// </summary>
    public class HitTintWaitsForTheShotTests {
        private const BindingFlags Field = BindingFlags.NonPublic | BindingFlags.Instance;

        [Test]
        public void ATargetWhoseShotIsInTheAir_KeepsItsTintUntilTheLanding() {
            var flying = new GameObject("flying").AddComponent<DirectionalSprite>();
            var struck = new GameObject("struck").AddComponent<DirectionalSprite>();
            try {
                var runtime = (WorldRuntime)FormatterServices.GetUninitializedObject(typeof(WorldRuntime));
                var landing = new HashSet<(int Slot, bool Party)> { (2, true) };
                var tints = new List<(DirectionalSprite, int, (int, bool))> {
                    (flying, 3, (2, true)),
                    (struck, 3, (0, false)),
                };
                typeof(WorldRuntime).GetField("_landing", Field).SetValue(runtime, landing);
                typeof(WorldRuntime).GetField("_deferredTints", Field).SetValue(runtime, tints);
                MethodInfo floatNumbers = typeof(WorldRuntime).GetMethod("FloatDamageNumbers", Field);

                floatNumbers.Invoke(runtime, null);
                Assert.AreEqual(3, Rung(struck), "control: a blow already landed shows its tint");
                Assert.AreEqual(0, Rung(flying), "the target of a bolt still in the air is not tinted yet");

                landing.Clear();
                floatNumbers.Invoke(runtime, null);
                Assert.AreEqual(3, Rung(flying), "the tint shows once the bolt lands");
                Assert.IsEmpty(tints);
            } finally {
                Object.DestroyImmediate(flying.gameObject);
                Object.DestroyImmediate(struck.gameObject);
            }
        }

        /// <summary>The number waits for the landing's burst: the original applies the hit after the
        /// particle burst (resolveRangedAttack @0x66114), so a flaming quarrel's number floated ~6 s early (TASK-1232).
        /// The recoil waits too: apply_damage sets it (applyDamageToActor @0x5f852), so a splash victim glowed through
        /// the whole burst when it was put on at the landing.</summary>
        [UnityTest]
        public System.Collections.IEnumerator TheLandingWaitsForTheBurst_NumberAndRecoilBoth() {
            var struck = new GameObject("struck").AddComponent<DirectionalSprite>();
            var arena = new GameObject("arena");
            PropertyInfo draining = typeof(SpellVfx).GetProperty(nameof(SpellVfx.Draining));
            try {
                var runtime = (WorldRuntime)FormatterServices.GetUninitializedObject(typeof(WorldRuntime));
                typeof(WorldRuntime).GetField("_landing", Field).SetValue(runtime, new HashSet<(int Slot, bool Party)>());
                typeof(WorldRuntime).GetField("_deferredTints", Field).SetValue(runtime,
                    new List<(DirectionalSprite, int, (int, bool))> { (struck, 3, (0, false)) });
                typeof(WorldRuntime).GetField("_arenaRoot", Field).SetValue(runtime, arena);
                draining.SetValue(null, 1);
                var land = (Cysharp.Threading.Tasks.UniTask)typeof(WorldRuntime).GetMethod("LandAsync", Field)
                    .Invoke(runtime, new object[] { arena });
                yield return null;
                yield return null;
                Assert.AreEqual(Cysharp.Threading.Tasks.UniTaskStatus.Pending, land.Status, "no number while the burst plays");
                Assert.AreEqual(0, Rung(struck), "no recoil while the burst plays");
                draining.SetValue(null, 0);
                yield return null;
                yield return null;
                Assert.AreEqual(Cysharp.Threading.Tasks.UniTaskStatus.Succeeded, land.Status, "the number once the burst is down");
                Assert.AreEqual(3, Rung(struck), "and the recoil with it");
            } finally {
                draining.SetValue(null, 0);
                Object.DestroyImmediate(struck.gameObject);
                Object.DestroyImmediate(arena);
            }
        }

        private static int Rung(DirectionalSprite s) =>
            (int)typeof(DirectionalSprite).GetField("_hitRung", Field).GetValue(s);
    }
}
