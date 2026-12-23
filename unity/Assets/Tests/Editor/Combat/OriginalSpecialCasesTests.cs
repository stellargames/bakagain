namespace BakAgain.Tests.Editor.Combat {
    using System.Collections.Generic;
    using BakAgain.Combat;
    using BakAgain.Core;
    using GameData;
    using GameData.Resources.Character;
    using GameData.Resources.Combat;
    using GameData.Resources.Data;
    using GameData.Resources.Object;
    using GameData.Resources.Spells;
    using GameData.Resources.World;
    using NUnit.Framework;
    using MeleeAttack = GameData.Resources.Combat.CombatActionDispatch.MeleeAttack;

    /// <summary>Rules the original hard-codes for one item, one creature or one chapter, run through the fight.</summary>
    public class OriginalSpecialCasesTests {
        private const byte CrystalStaff = 1, GuardaRevanche = 22, OtherSword = 5, Crossbow = 30, Quarrel = 0x24, Armour = 44;
        private static readonly System.Func<int, int> Low = _ => 0;

        private static ActorStat[] StatBlock() {
            var stats = new ActorStat[16];
            for (var i = 0; i < stats.Length; i++) {
                stats[i] = new ActorStat { Base = 20, Max = 99 };
            }
            stats[(int)ActorAttribute.Health] = new ActorStat { Base = 60, Max = 99 };
            stats[(int)ActorAttribute.Speed] = new ActorStat { Base = 5, Max = 99 };
            return stats;
        }

        private static ObjectInfo Sword(int number) => new ObjectInfo("O") {
            Number = number, Name = "sword", ObjectType = ObjectType.Sword,
            SwingBaseDamage = 8, ThrustBaseDamage = 6, InventorySlots = 1, MaxAmount = 1,
        };

        private static ObjectInfoSet Objects() => new ObjectInfoSet("O", new List<ObjectInfo> {
            Sword(GuardaRevanche), Sword(OtherSword),
            new ObjectInfo("O") {
                Number = Crossbow, Name = "crossbow", ObjectType = ObjectType.Crossbow,
                SwingBaseDamage = 30, InventorySlots = 1, MaxAmount = 1,
            },
            new ObjectInfo("O") {
                Number = Quarrel, Name = "quarrel", ObjectType = ObjectType.Misc,
                SwingBaseDamage = 30, InventorySlots = 1, MaxAmount = 25,
            },
            new ObjectInfo("O") {
                Number = Armour, Name = "armour", ObjectType = ObjectType.Armor, Race = Race.Elf,
                SwingAccuracy_ArmorMod_BowAccuracy = 40, InventorySlots = 1, MaxAmount = 1,
            },
        });

        private static SaveGameContainerData Pack(byte[] items) {
            var stored = new SaveGameInventoryItemData[items.Length];
            for (var i = 0; i < items.Length; i++) {
                stored[i] = new SaveGameInventoryItemData(items[i], 100, (ushort)ItemFlags.Equipped);
            }
            return new SaveGameContainerData(
                new SaveGameContainerLocationData(zone: 1, minChapter: 1, maxChapter: 9,
                    worldItemId: 0, x: 0, y: 0, actorNumber: 1),
                SaveGameContainerType.Inventory, numberOfItems: (byte)items.Length, capacity: 20, dataTypes: 0, items: stored,
                lockData: null, dialogData: null, shopData: null, encounterData: null,
                timestamp: null, globalStateIndex: null);
        }

        /// <summary>One hero at (3,4) carrying <paramref name="items"/> against the given creatures, from (4,7) on.</summary>
        private static (CombatRuntime Runtime, Combatant Hero, List<Combatant> Foes) Fight(
            byte[] items, int[] creatures, byte chapter = 1) {
            var session = new GameSession();
            session.SetActorStatsForTest(0, StatBlock());
            session.SetActiveParty(1, new byte[] { 0 });
            session.SetZoneContainersForTest(new SaveGameZoneContainerStateData(new[] {
                new SaveGameZoneContainerEntryData(1, 0, new[] { Pack(items) }),
            }), chapter: chapter);
            var slots = new List<short>();
            for (var i = 0; i < creatures.Length; i++) {
                slots.Add((short)(400 + i));
                session.SetRosterActorForTest(400 + i, StatBlock(), creatures[i], gridX: (byte)(4 + i), gridY: 7);
            }
            var entries = new PartyCombatEntries("P1.DAT", new List<SaveGameCombatData> {
                new SaveGameCombatData(0, 0, 3, 4, 0xff, 0xff, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0),
            });
            var runtime = new CombatRuntime(session, null, entries, Objects());
            CombatEncounter fight = runtime.EnterRoster(slots);
            return (runtime, fight.Party[0], fight.Enemies);
        }

        private static int Pool(Combatant c) => c.Health + c.Stamina;

        private static int Blow(byte sword, int creature, MeleeAttack attack) {
            var (runtime, hero, foes) = Fight(new[] { sword }, new[] { creature });
            int before = Pool(foes[0]);
            Assert.IsTrue(runtime.ResolveMelee(hero, foes[0], attack, Low).Hit);
            return before - Pool(foes[0]);
        }

        /// <summary>CalculateMeleeAttackDamage @0x6bba2 doubles the whole blow at 0x6bc25.</summary>
        [TestCase((int)CreatureType.MoredhelWarrior, MeleeAttack.Swing, 2)]
        [TestCase((int)CreatureType.MoredhelWarrior, MeleeAttack.Thrust, 2)]
        [TestCase((int)CreatureType.MoredhelSpellcaster, MeleeAttack.Swing, 2)]
        [TestCase((int)CreatureType.Rogue, MeleeAttack.Swing, 1)]
        public void TheGuardaRevancheDoublesItsBlowAgainstAMoredhel(int creature, MeleeAttack attack, int times) {
            // The armour share of a bare Defense is the same percentage of both blows, rounded down.
            Assert.That(Blow(GuardaRevanche, creature, attack),
                Is.EqualTo(times * Blow(OtherSword, creature, attack)).Within(1));
        }

        /// <summary>handleActorDeath @0x5f5f6 sets the countdown (0x5f727) whatever did the killing.</summary>
        [TestCase("blow")]
        [TestCase("bolt")]
        [TestCase("spell")]
        [TestCase("poison")]
        [TestCase("fire")]
        [TestCase("idol")]
        public void ANighthawkRisesHoweverItWasKilled(string by) {
            var (runtime, hero, foes) = Fight(new[] { OtherSword, Crossbow, Quarrel },
                new[] { SlayerRevival.TransformingType, SlayerRevival.RisenType });
            Combatant hawk = foes[0];
            hawk.Health = 1;
            hawk.Stamina = 0;
            hawk.Flags |= CombatantFlags.Fleeing;
            Kill(runtime, hero, hawk, by);

            Assert.IsTrue(hawk.IsDead, "control: it fell");
            Assert.That(hawk.RevivalCountdown,
                Is.InRange(SlayerRevival.MinimumCountdown, SlayerRevival.MaximumCountdown));
        }

        private static void Kill(CombatRuntime runtime, Combatant hero, Combatant foe, string by) {
            switch (by) {
                case "blow":
                    runtime.ResolveMelee(hero, foe, MeleeAttack.Thrust, Low);
                    break;
                case "bolt":
                    runtime.ResolveShot(hero, foe, 0, Low);
                    break;
                case "spell":
                    runtime.ResolveCast(hero, foe, new Spell("S") {
                        TargetingType = 1, Calculation = SpellCalculation.FixedAmount, Damage = 50,
                    }, 2, 4, Low);
                    break;
                case "poison":
                    foe.Flags |= CombatantFlags.Poisoned;
                    runtime.TickPoison(foe);
                    break;
                case "fire":
                    runtime.Grid.SetTileEffect(foe.X, foe.Y, (CombatTerrain)CombatCapability.DenyingTerrain, 3);
                    runtime.TickTerrainEffects(Low);
                    break;
                default:
                    runtime.KillForTest(foe);
                    break;
            }
        }

        /// <summary>applyDamageToActor @0x5f852 clears combatStatus_fleeing after a death (0x5fad6), so the
        /// end of the fight counts a body; a foe that got away, or that the Idol slew, keeps it.</summary>
        [TestCase("blow", false)]
        [TestCase("bolt", false)]
        [TestCase("spell", false)]
        [TestCase("poison", false)]
        [TestCase("fire", false)]
        [TestCase("idol", true)]
        public void AFoeStruckDownWhileFleeingIsABodyNotAnEscape(string by, bool stillFled) {
            var (runtime, hero, foes) = Fight(new[] { OtherSword, Crossbow, Quarrel }, new[] { (int)CreatureType.Rogue });
            foes[0].Health = 1;
            foes[0].Stamina = 0;
            foes[0].Flags |= CombatantFlags.Fleeing;

            Kill(runtime, hero, foes[0], by);

            Assert.IsTrue(foes[0].IsDead, "control: it fell");
            Assert.AreEqual(stillFled ? 0x82 : 0x81, CombatOutcomeDialog.For(runtime.Encounter, 2, trapPuzzle: false));
        }

        [Test]
        public void AWoundDoesNotStopAFoeFleeing() {
            var (runtime, hero, foes) = Fight(new[] { OtherSword }, new[] { (int)CreatureType.Rogue });
            foes[0].Flags |= CombatantFlags.Fleeing;

            Assert.IsTrue(runtime.ResolveMelee(hero, foes[0], MeleeAttack.Thrust, Low).Hit);

            Assert.IsFalse(foes[0].IsDead);
            Assert.AreNotEqual((CombatantFlags)0, foes[0].Flags & CombatantFlags.Fleeing);
        }

        /// <summary>tickTerrainEffectsAndDamageOccupants @0x6a1a5 asks check_spell_resistance(19) first (0x6a209).</summary>
        [Test]
        public void BurningGroundSparesACreatureThatResistsWrathOfKillian() {
            var (runtime, _, foes) = Fight(new byte[0], new[] { (int)CreatureType.Dread, (int)CreatureType.Rogue });
            var resists = new SpellAffinityTable("t");
            for (var i = 0; i <= TerrainDamage.ResistedAsSpell; i++) {
                resists.Spells.Add(new SpellAffinity { SpellNumber = i });
            }
            resists.Spells[TerrainDamage.ResistedAsSpell].CreatureTypes.Add((int)CreatureType.Dread);
            runtime.SpellResistance = resists;
            foreach (Combatant c in foes) {
                runtime.Grid.SetTileEffect(c.X, c.Y, (CombatTerrain)CombatCapability.DenyingTerrain, 3);
            }
            int dread = Pool(foes[0]), rogue = Pool(foes[1]);

            Assert.AreEqual(1, runtime.TickTerrainEffects(Low));

            Assert.AreEqual(dread, Pool(foes[0]));
            Assert.Less(Pool(foes[1]), rogue);
        }

        /// <summary>resolveSwingAttack @0x5fc69 leaves at 0x5fcbc when the swinger has one point left; the thrust
        /// has no such test. The player's own click is refused before this, so it is a monster's turn.</summary>
        [TestCase(MeleeAttack.Swing, false)]
        [TestCase(MeleeAttack.Thrust, true)]
        public void AMonsterOnItsLastPointCannotSwing(MeleeAttack attack, bool lands) {
            var (runtime, hero, foes) = Fight(new byte[0], new[] { (int)CreatureType.Rogue });
            foes[0].Health = 1;
            foes[0].Stamina = 0;
            int before = Pool(hero);

            Assert.AreEqual(lands, runtime.ResolveMelee(foes[0], hero, attack, Low).Hit);

            Assert.AreEqual(lands, Pool(hero) < before);
            Assert.AreEqual(1, Pool(foes[0]), "and it pays nothing");
            Assert.AreSame(hero, foes[0].Target, "it still took aim");
            Assert.AreEqual(lands, foes[0].SwingPending, "no swing is drawn");
            Assert.AreEqual(lands, hero.DamageFloat.HasValue, "and no \"miss\" floats");
        }

        /// <summary>canCastSpells @0x63c42: in chapter 8 a party member carrying no Crystal Staff cannot cast (0x63c80).</summary>
        [TestCase(8, false, false)]
        [TestCase(8, true, true)]
        [TestCase(7, false, true)]
        public void InChapterEightTheCastButtonNeedsTheCrystalStaff(int chapter, bool staff, bool canCast) {
            var (runtime, hero, foes) = Fight(staff ? new[] { CrystalStaff } : new byte[0],
                new[] { (int)CreatureType.Pantathian }, (byte)chapter);

            Assert.AreEqual(canCast, runtime.CapabilitiesFor(hero).CanCast);
            Assert.AreEqual(canCast, runtime.AvailabilityFor(hero)[CombatCommands.Command.Cast].Enabled);
            Assert.IsTrue(runtime.CapabilitiesFor(foes[0]).CanCast, "a monster has no such test there");
        }

        /// <summary>resolveRangedAttack @0x66114 -> applyDamageToActor -> getActorArmorRating @0x6bf43: the wearer's racial
        /// modifier counts against a bolt as it does against a blow.</summary>
        [Test]
        public void ArmoursRacialModifierCountsAgainstABolt() {
            int Taken(int modifier) {
                var (runtime, hero, foes) = Fight(new[] { Armour, Crossbow, Quarrel }, new[] { (int)CreatureType.Rogue });
                runtime.Affinity = new CombatAffinityTables("t") {
                    ClassGroupModifier = new[] { new[] { modifier, modifier, modifier, modifier } },
                };
                int before = Pool(hero);
                Assert.IsTrue(runtime.ResolveShot(hero, hero, 0, Low));
                return before - Pool(hero);
            }

            Assert.Greater(Taken(-50), Taken(0));
        }
    }
}
