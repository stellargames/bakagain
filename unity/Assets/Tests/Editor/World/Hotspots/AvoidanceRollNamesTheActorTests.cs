namespace BakAgain.Tests.Editor.World.Hotspots {
    using System.Collections.Generic;
    using BakAgain.Core;
    using BakAgain.World.Hotspots;
    using GameData;
    using GameData.Resources.Character;
    using GameData.Resources.Data;
    using GameData.Resources.World;
    using NUnit.Framework;

    /// <summary>
    /// The Stealth avoidance roll names its actor before it rolls, so a FAILED roll leaves @0 on the
    /// party's quietest member too. The original stores nEvtArgActor0 right after finding the extreme
    /// and before RND (combTrigger_phase2 @0x7409d, the original at 0x74120); the port stored it on success only, so after
    /// a failed roll the entry line's @0 was whatever an earlier write left (TASK-1223 D8).
    /// </summary>
    public class AvoidanceRollNamesTheActorTests {
        private static ActorStat[] Stats(int stealth) {
            var stats = new ActorStat[16];
            for (var i = 0; i < stats.Length; i++) {
                stats[i] = new ActorStat { Base = 20, Max = 99 };
            }
            stats[(int)ActorAttribute.Stealth] = new ActorStat { Base = (byte)stealth, Max = 99 };
            return stats;
        }

        private static (HotspotService Service, GameSession Session, TileEventTrigger Trigger) Build(int roll) {
            var session = new GameSession();
            session.SetActorStatsForTest(0, Stats(60));
            session.SetActorStatsForTest(1, Stats(10));
            session.SetActiveParty(2, new byte[] { 0, 1 });
            var trigger = new TileEventTrigger {
                Type = TileEventType.Comb, EntryNumber = 0, StartX = 0, StartY = 0, EndX = 7, EndY = 7,
            };
            var service = new HotspotService(null, null, session, null, random: _ => roll);
            service.SetZoneForTest(1,
                byChunk: new Dictionary<(int x, int y), List<TileEventTrigger>> {
                    [(0, 0)] = new List<TileEventTrigger> { trigger },
                },
                comb: new DefFamilyFile<DefCombEntry>("DEF_COMB.DAT",
                    new List<DefRecord<DefCombEntry>> {
                        new DefRecord<DefCombEntry> {
                            Status = 1,
                            Payload = new DefCombEntry { EncounterNumber = 40, Avoidable = true },
                        },
                    }));
            return (service, session, trigger);
        }

        [TestCase(0, true)]
        [TestCase(99, false)]
        public void TheRollNamesTheQuietestMember_WhetherItSucceedsOrNot(int roll, bool evades) {
            var (service, session, trigger) = Build(roll);
            session.PartyExtreme(ActorAttribute.Stealth, out int quietest);
            Assert.AreNotEqual(-1, quietest, "control: the party has a Stealth extreme");
            session.EventActor = 5; // stale, from an earlier line

            Assert.AreEqual(evades, service.RollEncounterAvoidance(trigger, scouted: true));
            Assert.AreEqual(quietest, session.EventActor);
        }
    }
}
