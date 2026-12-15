namespace BakAgain.Tests.Editor.Combat {
    using BakAgain.Combat;
    using BakAgain.Core;
    using GameData;
    using GameData.Resources.Character;
    using GameData.Resources.Combat;
    using GameData.Resources.Data;
    using NUnit.Framework;
    using System.Collections.Generic;

    /// <summary>
    /// An enemy that died in an earlier attempt at the same encounter is fielded dead (TASK-1061).
    /// </summary>
    /// <remarks>
    /// combatenc_load_encounter_actors copies each roster actor's whole saved combatData into the
    /// arena (combatenc_load_encounter_actors @0x6306d) and resets only its target (combatenc_load_encounter_actors @0x6306d), so the flags byte, combatStatus_incapacitated
    /// included, is what the fight starts with. Measured in the original on the c49 barn save: Nago
    /// read flags 0x03, never acted, and the fight ended when his three warriors fell.
    /// </remarks>
    public class SavedDeadEnemyTests {
        private static ActorStat[] StatBlock() {
            var stats = new ActorStat[16];
            for (var i = 0; i < stats.Length; i++) {
                stats[i] = new ActorStat { Base = 20, Max = 99 };
            }
            stats[(int)ActorAttribute.Health] = new ActorStat { Base = 40, Max = 99 };
            stats[(int)ActorAttribute.Stamina] = new ActorStat { Base = 20, Max = 99 };
            stats[(int)ActorAttribute.Speed] = new ActorStat { Base = 5, Max = 99 };
            return stats;
        }

        private static PartyCombatEntries Entries() =>
            new PartyCombatEntries("P1.DAT", new List<SaveGameCombatData> {
                new SaveGameCombatData(0, 0, 3, 4, 0xff, 0xff, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0),
            });

        private static (CombatRuntime Runtime, CombatEncounter Fight) Fight() {
            var session = new GameSession();
            session.SetActorStatsForTest(0, StatBlock());
            session.SetActiveParty(1, new byte[] { 0 });
            session.SetRosterActorForTest(400, StatBlock(), 12, gridX: 5, gridY: 5, dead: true);
            session.SetRosterActorForTest(401, StatBlock(), 12, gridX: 6, gridY: 5);
            var runtime = new CombatRuntime(session, null, Entries(), null);
            return (runtime, runtime.EnterRoster(new short[] { 400, 401 }));
        }

        [Test]
        public void ASavedDeadEnemyIsFieldedDead() {
            var (_, fight) = Fight();

            Assert.IsTrue(fight.Enemies[0].IsDead, "combatStatus_incapacitated in the saved record");
            Assert.IsFalse(fight.Enemies[1].IsDead, "a live record stays live");
        }

        /// <summary>
        /// A saved corpse's fall is not played again when the encounter is re-engaged (TASK-1181).
        /// </summary>
        /// <remarks>
        /// combat_arena_mode_enter gives a combatStatus_incapacitated enemy the death run's last frame, no wait
        /// (combat_arena_mode_enter @0x5f2c0, the original's combat_actor_anim_spr1_alt @0x5ef2d and startCreatureBitmapAnimation @0x5ec23), and outside a trap grid never places or
        /// registers it (combat_actor_place_on_free_tile @0x5c3f4), so the original does not draw it at all. Measured on the
        /// p145 save after a retreat: npc flags 0x03, three figures from the first frame.
        /// </remarks>
        [Test]
        public void ASavedDeadEnemyLiesDeadWithoutFallingAgain() {
            var (_, fight) = Fight();

            Assert.IsTrue(fight.Enemies[0].DeathShown, "the saved corpse's fall was shown in the earlier attempt");
            Assert.IsFalse(fight.Enemies[1].DeathShown, "a live enemy's fall has not happened yet");
        }

        [Test]
        public void ASavedDeadEnemyNeverActs() {
            var (runtime, fight) = Fight();
            var acted = new List<Combatant>();

            runtime.AdvanceToPartyTurn(m => acted.Add(m));

            CollectionAssert.DoesNotContain(acted, fight.Enemies[0]);
        }
    }
}
