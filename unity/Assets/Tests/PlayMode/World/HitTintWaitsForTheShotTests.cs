namespace BakAgain.Tests.PlayMode.World {
    using System.Collections.Generic;
    using System.Reflection;
    using System.Runtime.Serialization;
    using BakAgain.World;
    using BakAgain.World.Encounters;
    using NUnit.Framework;
    using UnityEngine;

    /// <summary>
    /// A struck target's hit tint waits for the shot to land. The original applies the hit after
    /// world_rndr_ranged_attack_anim (CBTAITRN.C:139-168); the port painted the held tint when the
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

        private static int Rung(DirectionalSprite s) =>
            (int)typeof(DirectionalSprite).GetField("_hitRung", Field).GetValue(s);
    }
}
