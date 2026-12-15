namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using BakAgain.World.Encounters;
    using GameData.Resources.Combat;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>
    /// The idle gait does not step an attacker in mid-swing: the swing owns its picture until it
    /// ends. The port stepped it, so a standing frame could flash through the swing and the swing
    /// then restored a stale one (TASK-1100 D6).
    /// </summary>
    public class IdleWaitsForTheSwingTests {
        [UnityTest]
        public IEnumerator ASwingingCombatantIsNotSteppedByTheIdle() {
            var arena = new GameObject("arena");
            try {
                var c = new Combatant { AnimDelay = 3 };
                var idle = arena.AddComponent<ArenaIdleAnimator>();
                idle.Bind((slot, party) => c, n => 0);
                var actor = new GameObject("actor");
                actor.transform.SetParent(arena.transform);
                actor.AddComponent<ArenaCombatant>().RosterSlot = 0;
                var sprite = actor.AddComponent<DirectionalSprite>();
                var swing = actor.AddComponent<AttackSwing>();

                swing.Running = true;
                int before = c.AnimTick;
                float until = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < until) {
                    yield return null;
                }
                Assert.AreEqual(before, c.AnimTick, "the idle does not tick a swinging combatant");

                swing.Running = false;
                until = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < until) {
                    yield return null;
                }
                Assert.AreNotEqual(before, c.AnimTick, "control: the idle ticks it once the swing is over");
            } finally {
                Object.DestroyImmediate(arena);
            }
        }

        /// <summary>
        /// A victim killed by a shot still in the air goes on breathing until it lands. The original
        /// redraws, and so steps, every actor through the flight (Combat_AnimateProjectileToTarget @0x2236d, the original's renderCombatGridScene @0x5dea8 ->
        /// the original's worldRender_actorAtTile @0x21f05) and kills only after it; the port froze the stand-in at the shot, which told
        /// the player the shot would kill (TASK-1227, forum p155).
        /// </summary>
        [UnityTest]
        public IEnumerator AKilledTargetsStandIn_BreathesUntilItsBlowLands() {
            const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
            var arena = new GameObject("arena");
            var standIn = new GameObject("standIn");
            var body = new GameObject("body");
            DeathCollapse fall = null;
            try {
                var c = new Combatant { AnimDelay = 3, Flags = CombatantFlags.Dead };
                Assert.IsTrue(c.IsDead, "the model already has it dead");
                arena.AddComponent<ArenaIdleAnimator>().Bind((slot, party) => c, n => 0);
                standIn.AddComponent<ArenaCombatant>().RosterSlot = 0;   // kept out of the arena's clear
                standIn.AddComponent<DirectionalSprite>();

                int before = c.AnimTick;
                float until = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < until) {
                    yield return null;
                }
                Assert.AreEqual(before, c.AnimTick, "control: a dead combatant's sprite alone is not stepped");

                fall = body.AddComponent<DeathCollapse>();
                typeof(DeathCollapse).GetField("_standIn", Any).SetValue(fall, standIn);
                typeof(DeathCollapse).GetMethod("EnterLine", Any).Invoke(null, new object[] { fall });
                until = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < until) {
                    yield return null;
                }
                Assert.AreNotEqual(before, c.AnimTick, "the stand-in breathes while its fall waits");
            } finally {
                if (fall != null) {
                    typeof(DeathCollapse).GetMethod("LeaveLine", Any).Invoke(null, new object[] { fall });
                }
                Object.DestroyImmediate(arena);
                Object.DestroyImmediate(standIn);
                Object.DestroyImmediate(body);
            }
        }

        /// <summary>
        /// The swing's last picture holds until the turn is handed on: a non-0 animation slot ends on
        /// its end frame and stays (advanceCreatureAnimationFrame @0x5d37a), released only when the next turn redraws the
        /// attacker (combat_arena_advance_turn? @0x6141c). The port snapped back to standing as the swing ended, before
        /// the victim fell (TASK-1100 D4). The idle must not step it either.
        /// </summary>
        [UnityTest]
        public IEnumerator AHeldSwingIsNotSteppedByTheIdle() {
            var arena = new GameObject("arena");
            try {
                var c = new Combatant { AnimDelay = 3 };
                var idle = arena.AddComponent<ArenaIdleAnimator>();
                idle.Bind((slot, party) => c, n => 0);
                var actor = new GameObject("actor");
                actor.transform.SetParent(arena.transform);
                actor.AddComponent<ArenaCombatant>().RosterSlot = 0;
                actor.AddComponent<DirectionalSprite>();
                var swing = actor.AddComponent<AttackSwing>();

                swing.Holding = true;
                int before = c.AnimTick;
                float until = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < until) {
                    yield return null;
                }
                Assert.AreEqual(before, c.AnimTick, "the last attack picture holds");
            } finally {
                Object.DestroyImmediate(arena);
            }
        }
    }
}
