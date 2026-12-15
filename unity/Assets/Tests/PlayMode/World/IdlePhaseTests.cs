namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using BakAgain.World.Encounters;
    using GameData.Resources.Combat;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>
    /// TASK-1168: the original starts each creature's idle at a random phase -- frame + RND(3) and a random tick counter
    /// (combat_actor_anim_rand_phase, @0x5ee32, from the original's combat_arena_mode_enter @0x5f2c0) -- and restarts the idle at the bottom of
    /// every ping-pong, which puts the 7-tick first delay back on that frame (advanceCreatureAnimationFrame @0x5d37a -> anim_play, loop_count 7).
    /// The port started every creature in lockstep and used the first delay once.
    /// </summary>
    public class IdlePhaseTests {
        [UnityTest]
        public IEnumerator AFightsFirstIdleStep_StartsAtARandomPhase() {
            var arena = new GameObject("arena");
            try {
                var c = new Combatant();
                DirectionalSprite sprite = Actor(arena, c, n => n == 3 ? 2 : n == 7 ? 5 : 0);
                yield return WaitFor(() => c.AnimDelay != 0);
                Assert.AreEqual(2, sprite.GaitFrame, "frame + RND(3)");
                Assert.AreEqual(7, c.AnimDelay, "the first delay");
                Assert.That(c.AnimTick, Is.GreaterThanOrEqualTo(5), "the tick counter starts at the roll, not 0");
            } finally {
                Object.DestroyImmediate(arena);
            }
        }

        [UnityTest]
        public IEnumerator EveryCycle_TheBottomFrameHoldsTheFirstDelay() {
            var arena = new GameObject("arena");
            try {
                var c = new Combatant { AnimDelay = 1 };
                DirectionalSprite sprite = Actor(arena, c, n => 0);
                sprite.SeedGait(1, advancing: false);
                yield return WaitFor(() => sprite.GaitFrame == 0);
                Assert.AreEqual(7, c.AnimDelay, "back at the bottom: the first delay again");
                yield return WaitFor(() => sprite.GaitFrame == 1);
                Assert.AreEqual(8, c.AnimDelay, "control: off the bottom, the rolled delay (8 + RND(8), roll 0)");
            } finally {
                Object.DestroyImmediate(arena);
            }
        }

        private static DirectionalSprite Actor(GameObject arena, Combatant c, System.Func<int, int> rnd) {
            arena.AddComponent<ArenaIdleAnimator>().Bind((slot, party) => c, rnd);
            var actor = new GameObject("actor");
            actor.transform.SetParent(arena.transform);
            actor.AddComponent<ArenaCombatant>().RosterSlot = 0;
            return actor.AddComponent<DirectionalSprite>();
        }

        private static IEnumerator WaitFor(System.Func<bool> done) {
            float until = Time.realtimeSinceStartup + 5f;
            while (!done() && Time.realtimeSinceStartup < until) {
                yield return null;
            }
            Assert.IsTrue(done(), "timed out");
        }
    }
}
