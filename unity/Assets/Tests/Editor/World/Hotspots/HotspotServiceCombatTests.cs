namespace BakAgain.Tests.Editor.World.Hotspots {
    using BakAgain.Tests.TestSupport;
    using BakAgain.Core;
    using BakAgain.World.Hotspots;
    using GameData;
    using GameData.Resources.Character;
    using GameData.Resources.Combat;
    using GameData.Resources.Data;
    using GameData.Resources.GameState;
    using GameData.Resources.World;

    using NUnit.Framework;
    using System.Collections.Generic;

    /// <summary>
    /// The wiring <c>HotspotService</c> owns around a fight — start, settle, retreat.
    /// </summary>
    /// <remarks>
    /// <b>This class had no test rig at all</b> (TASK-207). Its tests targeted the pure
    /// <c>HotspotRules</c> / <c>HotspotActivator</c> / <c>HotspotDispatcher</c>, so everything the
    /// service itself joins up was unasserted — which is how the fought flag came to be read by the
    /// activate pass and written by nothing, leaving every defeated encounter armed.
    ///
    /// <para>The seam is <c>SetZoneForTest</c>: the DEF tables are only ever filled by
    /// <c>LoadZoneAsync</c>, which wants the game archive.</para>
    /// </remarks>
    public class HotspotServiceCombatTests {
        private const int Zone = 1;
        private const long EncounterNumber = 40;
        private const short RosterSlot = 400;

        private static DefFamilyFile<DefCombEntry> CombTable(long encounter, bool avoidable = false,
            uint entryDialog = 0) =>
            new DefFamilyFile<DefCombEntry>("DEF_COMB.DAT",
                new List<DefRecord<DefCombEntry>> {
                    new DefRecord<DefCombEntry> {
                        Status = 1,
                        Payload = new DefCombEntry {
                            EncounterNumber = (uint)encounter, Avoidable = avoidable, DialogId1 = entryDialog,
                            // Four DISTINGUISHABLE landings, so a test can tell which one was
                            // picked rather than only that the party moved.
                            LandingDir1 = Landing(1),
                            LandingDir2 = Landing(2),
                            LandingDir4 = Landing(4),
                            LandingDir8 = Landing(8),
                        },
                    },
                });

        private static LandingPosition Landing(int direction) => new LandingPosition {
            FineX = 1000 * direction, FineY = 2000 * direction,
            RotationZ = (ushort)(0x1000 * direction),
        };

        private static TileEventTrigger CombTrigger(int postEventFlag = 0) => new TileEventTrigger {
            Type = TileEventType.Comb, EntryNumber = 0,
            StartX = 0, StartY = 0, EndX = 7, EndY = 7,
            OnFire = postEventFlag == 0
                ? null
                : new SetFlagEffect { Flag = postEventFlag, Set = true },
        };

        // The story flag a Comb hotspot guards — the original's setOnFireKey, which our extractor
        // reads into OnFire at the same offset.
        private const int PostEventFlag = 8100;
        private const int HotspotIndex = 3;

        private static ActorStat[] StatBlock(byte health = 40) {
            var stats = new ActorStat[16];
            for (var i = 0; i < stats.Length; i++) {
                stats[i] = new ActorStat { Base = 20, Max = 99 };
            }
            stats[(int)ActorAttribute.Health] = new ActorStat { Base = health, Max = 99 };
            stats[(int)ActorAttribute.Stamina] = new ActorStat { Base = 20, Max = 99 };
            stats[(int)ActorAttribute.Speed] = new ActorStat { Base = 5, Max = 99 };
            return stats;
        }

        /// <summary>The fixture's monster: a plain melee creature. Creature 12 has no MONST loaded here, so
        /// its live stats ARE its profile (TASK-1062) -- a casting or crossbow stat would make it cast or shoot.</summary>
        private static ActorStat[] MonsterBlock(byte health = 40) {
            ActorStat[] stats = StatBlock(health);
            stats[(int)ActorAttribute.AccuracyCasting] = new ActorStat { Base = 0, Max = 99 };
            stats[(int)ActorAttribute.AccuracyCrossbow] = new ActorStat { Base = 0, Max = 99 };
            return stats;
        }

        private sealed class Rig {
            public HotspotService Service;
            public GameSession Session;
            public readonly List<bool> Music = new();
            public int CameraResyncs;
        }

        /// <param name="roll">
        /// The <c>rnd(n)</c> the service uses. <b>Injected because the retreat's escape test is a
        /// d100 against a small chance</b> — an uncontrolled one makes the outcome a coin toss, and
        /// this fixture demonstrated exactly that: the escape test failed one gate run and passed
        /// the next with no file change in between.
        /// </param>
        private static Rig Build(int roll = 99, GameData.Resources.Config.StartData start = null,
            TrapData traps = null, System.Func<BakAgain.UI.Combat.CombatMenu> combatMenu = null,
            System.Func<bool> arenaBusy = null, BakAgain.UI.IDialogManager dialogs = null,
            long encounter = EncounterNumber, int creature = 12, uint entryDialog = 0,
            List<string> order = null, System.Action redrawArena = null,
            System.Action redrawEncounterActors = null) {
            var session = new GameSession();
            session.SetActorStatsForTest(0, StatBlock());
            session.SetActiveParty(1, new byte[] { 0 });
            session.SetRosterActorForTest(RosterSlot, MonsterBlock(), creature, gridX: 5, gridY: 5);
            session.SetEncounterRosterForTest((int)encounter, new short[] { RosterSlot });

            var rig = new Rig { Session = session };
            rig.Service = new HotspotService(null, null, session, dialogs,
                random: _ => roll,
                setCombatMusic: on => { rig.Music.Add(on); order?.Add(on ? "music on" : "music off"); },
                resyncCamera: () => rig.CameraResyncs++,
                combatMenuAccessor: combatMenu,
                arenaBusy: arenaBusy,
                redrawArena: redrawArena,
                redrawEncounterActors: redrawEncounterActors);
            rig.Service.SetZoneForTest(Zone,
                byChunk: new Dictionary<(int x, int y), List<TileEventTrigger>> {
                    [(0, 0)] = new List<TileEventTrigger> { CombTrigger() },
                },
                comb: CombTable(encounter, entryDialog: entryDialog), start: start, traps: traps);
            return rig;
        }

        private static int FoughtFlag(Rig rig) =>
            rig.Session.GetGlobalValue(HotspotRules.EncounterFoughtKey(EncounterNumber)) ?? 0;

        /// <summary>
        /// The entry line's wording follows the surprise roll: dialog Var 0 (<c>global_30000_evtArgCount</c>) is 0
        /// when the party got the drop, 1 when the roll failed and 2 when they were not here recently,
        /// written before the record plays (combTrigger_phase2 @0x7409d). Dialog 21 branches on it, so
        /// left stale it told the player they had the drop on fights where the enemy moved first.
        /// </summary>
        [TestCase(0, 0L, 0, true)]      // a roll at or under Stealth 20: the drop
        [TestCase(99, 0L, 1, false)]    // the roll failed
        [TestCase(0, 100000L, 2, false)] // last seen long ago: no roll at all
        public void TheEntryLineIsToldHowTheFightOpens(int roll, long gameTime, int expectedVar0,
            bool expectedDrop) {
            Rig rig = Build(roll: roll);
            rig.Session.GameTimeIn2Seconds = gameTime;
            // A stale value an earlier dialog left behind: 0 reads as "the party has the drop".
            rig.Session.SetGlobalValue(GameStateEventFields.FieldBase, expectedVar0 == 0 ? 3 : 0);

            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));

            Assert.AreEqual(expectedVar0, rig.Session.GetGlobalValue(GameStateEventFields.FieldBase));
            Assert.AreEqual(expectedDrop, rig.Service.Combat.PartyHasTheDrop);
        }

        [Test]
        public void StartCombatOpensTheFightAndTurnsTheMusicOn() {
            Rig rig = Build();

            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));

            Assert.IsNotNull(rig.Service.Combat.Encounter);
            Assert.AreEqual(1, rig.Service.Combat.Encounter.Enemies.Count);
            CollectionAssert.Contains(rig.Music, true);
            Assert.AreEqual(EncounterNumber, rig.Service.FightingEncounter);
        }

        [Test]
        public void AnArmedSpellRecordsTheTargetUnderTheCursor_AndKeepsItOverACellItCannotAim() {
            // TASK-540. Case 4 of combat_arena_resolve_menu_action writes the cursor's combatant on
            // every pass the cell is a legal aim (combat_arena_resolve_menu_action @0x626ca), with no click; any other cell drops
            // the state for that pass and clears nothing. Live on SAVE88 with Invitation armed, Owyn's
            // target became the troll under the cursor and stayed on it over an empty cell and himself.
            Rig rig = Build();
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Combatant acting = fight.Current;
            Assert.IsNotNull(acting, "the fixture needs a party member's turn");
            Assert.IsTrue(acting.IsPartyMember);
            Combatant enemy = fight.Enemies[0];
            int livingActorAim = System.Linq.Enumerable.First(System.Linq.Enumerable.Range(0, 9),
                t => GameData.Resources.Spells.SpellTargetingRules.AimOf(t)
                    == GameData.Resources.Spells.SpellTargetingRules.Aim.LivingActor);
            rig.Service.ArmSpellForTest(
                new GameData.Resources.Spells.Spell("S") { TargetingType = livingActorAim }, 0, 5);

            rig.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreSame(enemy, acting.Target, "hovering a legal target records it");

            rig.Service.CombatPanelContent(-1, partyMember: false);
            Assert.AreSame(enemy, acting.Target, "an empty cell is no aim, and clears nothing");

            rig.Service.CombatPanelContent(acting.PartySlot, partyMember: true);
            Assert.AreSame(enemy, acting.Target, "nor does the caster's own cell");
        }

        [Test]
        public void AnArmedSpellOutlinesTheTargetItWouldTakeInCyan_AndNothingWhereItWouldNot() {
            // TASK-929. With a spell armed the turn loop draws the cursor marker as stateA 4 -- COMBAT.TBL
            // shape 0's face 4, pen 208, cyan (RenderWorldView @0x22069, the original's runCombatEncounter @0x62aaa) -- only while
            // combat_arena_disp_spell_action accepts the cell; anywhere else stateA is -1 and no square
            // is drawn (combat_arena_disp_spell_action @0x62360). Not the melee preview's yellow face 0.
            Rig rig = Build(start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 });
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Combatant acting = fight.Current;
            Assert.IsTrue(acting?.IsPartyMember ?? false, "the fixture needs a party member's turn");
            int livingActorAim = System.Linq.Enumerable.First(System.Linq.Enumerable.Range(0, 9),
                t => GameData.Resources.Spells.SpellTargetingRules.AimOf(t)
                    == GameData.Resources.Spells.SpellTargetingRules.Aim.LivingActor);
            rig.Service.ArmSpellForTest(
                new GameData.Resources.Spells.Spell("S") { TargetingType = livingActorAim }, 0, 5);

            int Edges(BakAgain.World.Encounters.ArenaOverlayKind kind) => System.Linq.Enumerable.Count(
                rig.Service.ActingCellSegments(), s => s.Kind == kind);

            rig.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(4, Edges(BakAgain.World.Encounters.ArenaOverlayKind.AimCell),
                "the enemy the spell would take is outlined");
            Assert.AreEqual(0, Edges(BakAgain.World.Encounters.ArenaOverlayKind.TargetCell),
                "in the aim's colour, not the melee preview's");

            rig.Service.CombatPanelContent(acting.PartySlot, partyMember: true);
            Assert.AreEqual(0, Edges(BakAgain.World.Encounters.ArenaOverlayKind.AimCell),
                "the caster's own cell is no target for it, so no outline");
        }

        [Test]
        public void AnAimedSpellQuotesItsHitChanceOnTheFoe_AnAutoHitSpellQuotesNone() {
            // TASK-1026: Enhanced lists the aim panel's hit chance on every foe (combat_arena_draw_tgt_info_hud @0x60a71: the rows show
            // for a type-0 spell over a living enemy it takes). An auto-hit spell (type 1) has no rows.
            (Rig rig, CombatEncounter fight, Combatant acting) = ArmedFight(0);
            int expected = rig.Service.Combat.SpellTargetStats(acting, fight.Enemies[0],
                new GameData.Resources.Spells.Spell("S") { TargetingType = 0 }, 0, 5).Accuracy;
            Assert.AreEqual(expected, rig.Service.AimHitPercent(0), "the panel's own number");
            Assert.IsNull(rig.Service.AimHitPercent(1), "no such foe");

            (Rig auto, _, _) = ArmedFight(1);
            Assert.IsNull(auto.Service.AimHitPercent(0), "an auto-hit spell rolls nothing");
        }

        /// <summary>A party member's turn in the one-member, one-enemy fixture, a spell of this type armed.</summary>
        private static (Rig Rig, CombatEncounter Fight, Combatant Acting) ArmedFight(int targetingType) {
            Rig rig = Build(start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 });
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Assert.IsTrue(fight.Current?.IsPartyMember ?? false, "the fixture needs a party member's turn");
            rig.Service.ArmSpellForTest(
                new GameData.Resources.Spells.Spell("S") { TargetingType = targetingType }, 0, 5);
            return (rig, fight, fight.Current);
        }

        private static int AimEdges(Rig rig) => System.Linq.Enumerable.Count(
            rig.Service.ActingCellSegments(), s => s.Kind == BakAgain.World.Encounters.ArenaOverlayKind.AimCell);

        private static Combatant Bystander(int partySlot, int x, int y) => new Combatant {
            PartySlot = partySlot, ClassId = 2, Health = 20, Stamina = 20, X = x, Y = y,
            Flags = CombatantFlags.Ready,
        };

        [Test]
        public void ATypeZeroSpellNeedsALineOfFire_ALivingCombatantInTheWayRefusesTheCell() {
            // TASK-930. Type 0 (Flamecast) takes a living encounter actor only when its tile has the
            // move map's bit 2 (combat_arena_disp_spell_action @0x62360), which combatGrid_buildReachAndFireMap sets when
            // combat_actor_trace_proj_path reaches the occupant (combatGrid_buildReachAndFireMap @0x2fa9a): a living
            // combatant other than shooter and target on the way stops it (combat_actor_trace_proj_path @0x5da59).
            // Types 1/4 have no such test (combat_arena_disp_spell_action @0x62360).
            (Rig rig, CombatEncounter fight, Combatant acting) = ArmedFight(0);
            Combatant enemy = fight.Enemies[0];
            acting.X = 2; acting.Y = 2;
            enemy.X = 5; enemy.Y = 2;
            Combatant blocker = Bystander(0, 4, 2);
            fight.Enemies.Add(blocker);

            int blockedLines = rig.Service.CombatPanelContent(0, partyMember: false).Lines.Count;
            Assert.AreEqual(0, AimEdges(rig), "the blocked enemy gets no aim ring");
            Assert.IsFalse(rig.Service.CastAcceptedAtCell(5, 2), "touch offers no Cast there");
            rig.Service.ResolveCombatTargetClick(0, partyMember: false, isPrimary: true);
            Assert.IsTrue(acting.CanAct(strict: true), "the click on the blocked enemy casts nothing");

            blocker.Y = 4;
            int clearLines = rig.Service.CombatPanelContent(0, partyMember: false).Lines.Count;
            Assert.AreEqual(4, AimEdges(rig), "the control: with the line clear the same enemy is taken");
            // The Accuracy/Damage rows draw only while stateA is 4, i.e. while the cell is accepted
            // (combat_arena_draw_tgt_info_hud, @0x60a71).
            Assert.AreEqual(clearLines - 4, blockedLines, "the refused enemy gets no Accuracy/Damage rows (two label+value pairs)");
        }

        [Test]
        public void ATypeZeroSpellNeedsALineOfFire_GroundThatStopsAProjectileRefusesTheCellToo() {
            // Trap audit #4: the same trace runs the cell effect with do_apply = 0 (combat_actor_trace_proj_path @0x5da59), so
            // out-of-bounds ground, an opaque diamond or a wreck on the way ends it as a living
            // combatant does (combat_actor_tile_entry_effect @0x5d933).
            (Rig rig, CombatEncounter fight, Combatant acting) = ArmedFight(0);
            Combatant enemy = fight.Enemies[0];
            acting.X = 2; acting.Y = 2;
            enemy.X = 5; enemy.Y = 2;
            rig.Service.Combat.Grid.SetTerrain(4, 2, CombatTerrain.OutOfBounds);

            rig.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(0, AimEdges(rig), "the wall between them refuses the enemy");

            rig.Service.Combat.Grid.SetTerrain(4, 2, CombatTerrain.Open);
            rig.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(4, AimEdges(rig), "the control: open ground lets the line through");
        }

        [Test]
        public void ATypeOneSpellIgnoresTheLineOfFire() {
            // The control for the above: types 1/4 ask only for a living encounter actor.
            (Rig rig, CombatEncounter fight, Combatant acting) = ArmedFight(1);
            Combatant enemy = fight.Enemies[0];
            acting.X = 2; acting.Y = 2;
            enemy.X = 5; enemy.Y = 2;
            fight.Enemies.Add(Bystander(0, 4, 2));

            rig.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(4, AimEdges(rig));
        }

        [Test]
        public void AnEnemyAimedSpellRefusesThePartysSummon() {
            // TASK-930. Types 0, 1 and 4 take only IsActorInActorTable (combat_arena_disp_spell_action @0x62360),
            // a member of pActorTable_A (IsActorInActorTable @0x644cd), which is the enemy array while the party
            // aims (combat_arena_mode_enter @0x5f2c0). A summon joins the party's array (combat_summon_creature ->
            // combat_actor_slot_append, the original game, @0x5c502), so it is no encounter actor.
            foreach (int type in new[] { 0, 1, 4 }) {
                (Rig rig, CombatEncounter fight, Combatant acting) = ArmedFight(type);
                acting.X = 2; acting.Y = 2;
                fight.Party.Add(Bystander(0, 3, 3));   // PartySlot 0 on the party's side: a summon
                rig.Service.CombatPanelContent(0, partyMember: true);
                Assert.AreEqual(0, AimEdges(rig), $"type {type} takes no summon");
            }

            foreach (int type in new[] { 2, 3 }) {
                // Already refused before TASK-930: actorNumber_ 0 (combat_arena_disp_spell_action @0x62360), which every summon has.
                (Rig rig, CombatEncounter fight, Combatant acting) = ArmedFight(type);
                acting.X = 2; acting.Y = 2;
                fight.Party.Add(Bystander(0, 3, 3));
                rig.Service.CombatPanelContent(0, partyMember: true);
                Assert.AreEqual(0, AimEdges(rig), $"type {type} takes no summon");
            }
        }

        [Test]
        public void FinalRestRefusesADeadPartyMember_AndTakesADeadEnemy() {
            // TASK-930. Type 7 asks combat_actor_encounter_at_tile (combat_arena_disp_spell_action @0x62360, @0x5c7ac).
            (Rig r7, CombatEncounter f7, Combatant a7) = ArmedFight(7);
            a7.X = 2; a7.Y = 2;
            Combatant downed = Bystander(2, 3, 3);
            downed.Flags = CombatantFlags.Dead;
            f7.Party.Add(downed);
            r7.Service.CombatPanelContent(2, partyMember: true);
            Assert.AreEqual(0, AimEdges(r7), "Final Rest takes no dead party member");
            f7.Enemies[0].Flags = CombatantFlags.Dead;
            r7.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(4, AimEdges(r7), "the control: it takes a dead enemy");
        }

        // ---------------------------------------------------------------- TASK-931: the other markers

        /// <summary>A party member's turn in the one-member, one-enemy fixture, with nothing armed.</summary>
        private static (Rig Rig, CombatEncounter Fight, Combatant Acting) PartyTurn(TrapData traps = null,
            System.Func<BakAgain.UI.Combat.CombatMenu> combatMenu = null, System.Func<bool> arenaBusy = null) {
            Rig rig = Build(start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 },
                traps: traps, combatMenu: combatMenu, arenaBusy: arenaBusy);
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Assert.IsTrue(fight.Current?.IsPartyMember ?? false, "the fixture needs a party member's turn");
            return (rig, fight, fight.Current);
        }

        /// <summary>TASK-1197: the Classic menu stays up while enemy turns play out, and a press then acted
        /// on the monster whose turn it was (Defend gave it Parry, Rest healed it). The original reads the
        /// menu only once a party member is current: combat_arena_advance_turn? runs every encounter
        /// actor's turn inside its own loop (combat_arena_advance_turn? @0x6141c).</summary>
        [Test]
        public void APressDuringAnEnemysTurnDoesNothingToTheEnemy() {
            Rig rig = Build(start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 });
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 8 && (fight.Current == null || fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Combatant enemy = fight.Current;
            Assert.IsFalse(enemy?.IsPartyMember ?? true, "the fixture needs an enemy's turn");
            enemy.Flags &= ~CombatantFlags.Parry;

            rig.Service.OnCombatCommandForTest(CombatCommands.Command.Defend, CombatCommands.DefendId);

            Assert.AreEqual((CombatantFlags)0, enemy.Flags & CombatantFlags.Parry, "the enemy was not made to defend");
        }

        private static int Edges(Rig rig, BakAgain.World.Encounters.ArenaOverlayKind kind) =>
            System.Linq.Enumerable.Count(rig.Service.ActingCellSegments(), s => s.Kind == kind);

        /// <summary>A cell nobody stands on that the grid does not block and the acting member can walk to.</summary>
        private static (int, int) FreeMovableCell(Rig rig, Combatant acting) {
            for (int y = 0; y < CombatGrid.Height; y++) {
                for (int x = 0; x < CombatGrid.Width; x++) {
                    if (!rig.Service.Combat.Grid.IsBlocked(x, y) && rig.Service.Combat.CombatantAtCell(x, y) == null
                        && rig.Service.Combat.CellMovable(acting, x, y)) {
                        return (x, y);
                    }
                }
            }
            Assert.Fail("the fixture has no free movable cell");
            return (-1, -1);
        }

        [Test]
        public void InspectArmed_TheCursorCellIsMarkedNearWhite_WhateverStandsOnIt() {
            // Inspect is stateA 3 (combat_arena_show_message_by_id @0x61f79); combat_arena_disp_spell_action never refuses it
            // (its invalid tests skip 3, the original's combat_arena_disp_spell_action @0x62360), and only an off-grid cursor (move cost
            // 1000) turns it to -1 (combat_arena_resolve_menu_action @0x626ca). So the turn loop draws face 3, pen 175 near-white,
            // on every cell under the cursor (runCombatEncounter @0x62aaa), and no move marker.
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn();
            Combatant enemy = fight.Enemies[0];
            (int, int) free = FreeMovableCell(rig, acting);

            rig.Service.CursorCell = free;
            Assert.AreEqual(4, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.MoveCell),
                "the control: unarmed, the free cell takes the move marker");
            Assert.AreEqual(0, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.PickCell));

            rig.Service.OnCombatCommandForTest(CombatCommands.Command.Inspect, CombatCommands.InspectId);
            Assert.AreEqual(CombatCommandOutcome.PendingMode.InspectTarget, rig.Service.PendingModeForTest);
            foreach ((int, int) cell in new[] { free, (enemy.X, enemy.Y) }) {
                rig.Service.CursorCell = cell;
                rig.Service.CombatPanelContent(-1, partyMember: false);
                Assert.AreEqual(4, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.PickCell),
                    $"Inspect marks {cell} near-white");
                Assert.AreEqual(0, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.MoveCell), "and no move marker");
                Assert.AreEqual(0, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.AimCell));
            }
            // On the acting member's own cell the actors' pass draws face 2 over it (renderCombatGridScene @0x5dea8):
            // live in the original, only the green square shows there.
            rig.Service.CursorCell = (acting.X, acting.Y);
            Assert.AreEqual(0, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.PickCell), "the green covers it");
            Assert.AreEqual(4, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.ActingCell));
            rig.Service.CursorCell = null;
            Assert.AreEqual(0, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.PickCell), "off the grid, none");
        }

        [Test]
        public void ASummonItemsTilePick_MarksAnUnblockedCellNearWhite_AndNotAnOccupiedOne() {
            // combat_pick_summon_tile (@0x6758f), raised by the item summons (combat_arena_resume_dispatch @0x61b6c):
            // face 3 on an in-range cell GridCellIsBlocked passes, -1 elsewhere.
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn();
            Combatant enemy = fight.Enemies[0];
            (int, int) free = FreeMovableCell(rig, acting);
            rig.Service.UseCombatItemForTest(0x09);

            rig.Service.CursorCell = free;
            Assert.AreEqual(4, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.PickCell), "the free cell is marked");
            Assert.AreEqual(0, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.MoveCell), "and is no move");
            rig.Service.CursorCell = (enemy.X, enemy.Y);
            Assert.AreEqual(0, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.PickCell), "the enemy's cell is blocked");
        }

        [Test]
        public void AnArmedItemOutlinesTheEnemyItWouldTakeInCyan_AndAnAdjacentOnlyItemOnlyWhenOrthogonal() {
            // combatTargetingLoop (@0x61a67): face 4 under the cursor while it is on an
            // encounter actor (combat_actor_terr_under_cur: the living only), orthogonally adjacent for the
            // two arms that ask (0x32, 0x33: requires_action_pred 1); -1 otherwise.
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn();
            Combatant enemy = fight.Enemies[0];
            acting.X = 2; acting.Y = 2;
            enemy.X = 5; enemy.Y = 2;
            rig.Service.UseCombatItemForTest(0x0c);
            Assert.AreEqual(CombatCommandOutcome.PendingMode.TargetSelection, rig.Service.PendingModeForTest);

            rig.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(4, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.AimCell), "any enemy, for 0x0c");
            rig.Service.CombatPanelContent(acting.PartySlot, partyMember: true);
            Assert.AreEqual(0, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.AimCell), "not the user");

            (Rig rig2, CombatEncounter fight2, Combatant acting2) = PartyTurn();
            Combatant enemy2 = fight2.Enemies[0];
            acting2.X = 2; acting2.Y = 2;
            enemy2.X = 5; enemy2.Y = 2;
            rig2.Service.UseCombatItemForTest(0x32);
            rig2.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(0, Edges(rig2, BakAgain.World.Encounters.ArenaOverlayKind.AimCell), "0x32: too far");
            enemy2.X = 3; enemy2.Y = 3;
            rig2.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(0, Edges(rig2, BakAgain.World.Encounters.ArenaOverlayKind.AimCell), "0x32: diagonal is not adjacent");
            enemy2.X = 3; enemy2.Y = 2;
            rig2.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(4, Edges(rig2, BakAgain.World.Encounters.ArenaOverlayKind.AimCell), "0x32: orthogonal");
        }

        [Test]
        public void ASummonItemHoldsTheTurnUntilItsTileIsPicked_AndNothingElseAnswersMeanwhile() {
            // The item summons pick their tile inside the pack's dispatch (combat_summon_creature(id, 1) ->
            // combat_pick_summon_tile, the original's combat_arena_resume_dispatch @0x61b6c, @0x6758f), a loop that draws only the
            // tile marker and takes only a tile; case 22 clears combatStatus_mayAct after it (combat_arena_show_message_by_id @0x61f79).
            // Live with Eliaem's Heart: Owyn's green square stayed up, E#0's cell had no marker, and the
            // placement ended Owyn's turn. The port spent the turn at the pack's close, so the next
            // member's melee preview drew its yellow ring during the pick.
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn();
            Combatant enemy = fight.Enemies[0];
            acting.X = 3; acting.Y = 3;
            enemy.X = 4; enemy.Y = 4;
            rig.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(4, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.TargetCell),
                "the control: unarmed, the adjacent enemy takes the melee ring");
            (int, int) free = FreeMovableCell(rig, acting);
            rig.Service.Combat.MonsterTemplates = new Dictionary<int, GameData.Resources.Monster.MonsterStats> {
                [0x38] = new GameData.Resources.Monster.MonsterStats("MONST56") {
                    CreatureId = 0x38,
                    Health = new GameData.Resources.Monster.StatRange { Min = 40, Max = 40 },
                    Stamina = new GameData.Resources.Monster.StatRange { Min = 20, Max = 20 },
                    Speed = new GameData.Resources.Monster.StatRange { Min = 4, Max = 4 },
                },
            };

            rig.Service.UseCombatItemForTest(0x09);

            Assert.AreSame(acting, fight.Current, "the pick happens on the user's turn");
            Assert.IsTrue(acting.CanAct(strict: true), "which the closing pack did not spend");
            rig.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(0, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.TargetCell), "no melee ring meanwhile");
            int health = enemy.Health;
            rig.Service.ResolveCombatTargetClick(0, partyMember: false, isPrimary: true);
            Assert.AreEqual(health, enemy.Health, "a click on the enemy is no attack meanwhile");
            Assert.IsTrue(acting.CanAct(strict: true));

            rig.Service.ResolveCombatGroundClick(rig.Service.CellCentreWorld(free.Item1, free.Item2).Value);
            Assert.IsNotNull(rig.Service.Combat.CombatantAtCell(free.Item1, free.Item2), "the tile took the creature");
            Assert.IsFalse(acting.CanAct(strict: true), "and the placement spent the turn");
        }

        [Test]
        public void AnArmedItemThatActsOnItsTargetSpendsTheTurn() {
            // Case 22 of combat_arena_show_message_by_id: after combat_arena_suspend_char_screen returns
            // (its resume_dispatch ran the item's pick and effect, the original's combat_arena_resume_dispatch @0x61b6c), a use that armed no
            // spell clears combatStatus_mayAct (combat_arena_show_message_by_id @0x61f79). Live: the Idol of Lassur on E#0 left Owyn's flags
            // 0x00 and the turn went to Locklear; the port kept Owyn ready.
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn();
            Combatant enemy = fight.Enemies[0];
            rig.Service.UseCombatItemForTest(0x0c);
            Assert.IsTrue(acting.CanAct(strict: true), "the control: arming spends nothing");

            rig.Service.ResolveCombatTargetClick(0, partyMember: false, isPrimary: true);

            Assert.IsTrue(enemy.IsDead, "the Idol took the enemy");
            Assert.IsFalse(acting.CanAct(strict: true), "and the turn is spent");
        }

        [TestCase(0, true)]
        [TestCase(29, true)]
        [TestCase(30, false)]
        [TestCase(99, false)]
        public void RoricsSealGoesOffInTheUsersOwnHandBelowThirty(int roll, bool backfires) {
            // TASK-1007. Case 0x0f (combat_arena_resume_dispatch @0x61b6c): after the pick, RND(100) < 0x1e casts Mind Melt
            // (0x16, -0xf) at pCurrentActor instead of the picked target.
            var rig = Build(roll: roll, start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 });
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Combatant acting = fight.Current;
            Assert.IsTrue(acting?.IsPartyMember ?? false, "the fixture needs a party member's turn");
            Combatant enemy = fight.Enemies[0];
            var spells = new GameData.Resources.Spells.SpellList("SPELLS.DAT");
            spells.Spells[0x16] = new GameData.Resources.Spells.Spell("Mind Melt") {
                MinimumCost = 5, MaximumCost = 15, IsMartial = true, TargetingType = 1,
                Calculation = GameData.SpellCalculation.CostTimesDamage, Damage = 3,
            };
            rig.Service.SpellsForTest = spells;
            int userHealth = acting.Health, enemyHealth = enemy.Health;

            rig.Service.UseCombatItemForTest(0x0f);
            rig.Service.ResolveCombatTargetClick(0, partyMember: false, isPrimary: true);

            Assert.AreEqual(backfires, acting.Health < userHealth, "the user is hit only on a backfire");
            Assert.AreEqual(!backfires, enemy.Health < enemyHealth, "the target is hit only without one");
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator AMonstersTurnEndsOnlyOnceTheArenaHasPlayedIt() {
            // TASK-1011. Spell_RunAnimationEffect plays the effect inside the cast (@0x6782f and Cast_Black_Nimbus @0x67a82), so a
            // turn ends only once its effect has landed. The party's settle already waited on the
            // arena; a monster's paced turn handed on after its fixed beat whatever was still playing.
            var busy = false;
            (Rig rig, CombatEncounter fight, Combatant member) = PartyTurn(arenaBusy: () => busy);
            // Adjacent, so it strikes where it stands and its own beat is the short one.
            fight.Enemies[0].X = member.X + 1;
            fight.Enemies[0].Y = member.Y;
            Cysharp.Threading.Tasks.UniTask turn = rig.Service.RunEnemyTurnPacedForTest(fight.Enemies[0]);
            float until = UnityEngine.Time.realtimeSinceStartup + 3f;
            while (UnityEngine.Time.realtimeSinceStartup < until && (turn.Status == Cysharp.Threading.Tasks.UniTaskStatus.Pending)) {
                yield return null;
            }
            Assert.AreEqual(Cysharp.Threading.Tasks.UniTaskStatus.Succeeded, turn.Status, "the control: an idle arena lets the turn end");

            busy = true;
            turn = rig.Service.RunEnemyTurnPacedForTest(fight.Enemies[0]);
            until = UnityEngine.Time.realtimeSinceStartup + 3f;
            while (UnityEngine.Time.realtimeSinceStartup < until) {
                yield return null;
            }
            Assert.IsFalse((turn.Status != Cysharp.Threading.Tasks.UniTaskStatus.Pending), "the turn waits while the arena plays");

            busy = false;
            until = UnityEngine.Time.realtimeSinceStartup + 3f;
            while (UnityEngine.Time.realtimeSinceStartup < until && !(turn.Status != Cysharp.Threading.Tasks.UniTaskStatus.Pending)) {
                yield return null;
            }
            Assert.IsTrue((turn.Status != Cysharp.Threading.Tasks.UniTaskStatus.Pending), "and ends once it has played");
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator AMonstersTurnWaitsForItsFraming_AndHoldsItsBeat() {
            // TASK-972, owner's phone round 4: Enhanced frames the monster before it acts and holds a beat after.
            (Rig rig, CombatEncounter fight, Combatant member) = PartyTurn();
            Combatant monster = fight.Enemies[0];
            // At range, so its turn WALKS: a turn run before the framing ends would show as a move (review M4).
            monster.X = member.X;
            monster.Y = member.Y < 6 ? 12 : 0;
            (int X, int Y) post = (monster.X, monster.Y);
            var framed = new Cysharp.Threading.Tasks.UniTaskCompletionSource();
            rig.Service.BeforeEnemyTurn = _ => framed.Task;
            int beats = 0;
            rig.Service.EnemyTurnBeatSeconds = () => { beats++; return 1.5f; };

            Cysharp.Threading.Tasks.UniTask turn = rig.Service.RunEnemyTurnPacedForTest(monster);
            yield return null;
            Assert.AreEqual(Cysharp.Threading.Tasks.UniTaskStatus.Pending, turn.Status);
            for (int i = 0; i < 5; i++) {
                yield return null;
            }
            Assert.AreEqual(post, (monster.X, monster.Y), "the turn has not run before the framing ends");
            Assert.AreEqual(0, beats);

            framed.TrySetResult();
            float start = UnityEngine.Time.realtimeSinceStartup;
            while (turn.Status == Cysharp.Threading.Tasks.UniTaskStatus.Pending && UnityEngine.Time.realtimeSinceStartup < start + 5f) {
                yield return null;
            }
            Assert.AreEqual(Cysharp.Threading.Tasks.UniTaskStatus.Succeeded, turn.Status);
            Assert.AreNotEqual(post, (monster.X, monster.Y), "the control: once framed, the monster walks");
            Assert.AreEqual(1, beats, "the beat follows the turn, once");
            // The still beat (0.35 s) plus the held 1.5 s; Delay is game time, so allow for a slow frame either way.
            Assert.GreaterOrEqual(UnityEngine.Time.realtimeSinceStartup - start, 1.5f, "the beat is held after the action");
        }

        // ---------------------------------------------------------------- TASK-947: the HUD while an item aims

        private static string FirstLine(Rig rig, int slot, bool member) {
            var lines = rig.Service.CombatPanelContent(slot, member).Lines;
            return lines == null || lines.Count == 0 ? null : lines[0].Text;
        }

        [Test]
        public void AnArmedItemsPanelSaysChooseATarget_AndNothingElse() {
            // combatTargetingLoop redraws combat_arena_draw_tgt_info_hud(0, -1, 0, 0) on every pass
            // (combatTargetingLoop @0x61a67): no spell record, so the prompt alone (combat_arena_draw_tgt_info_hud @0x60a71). Live with the Idol of
            // Lassur: "Choose a target", nothing under it, over E#0, an empty cell and Owyn; the port was blank.
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn();
            Assert.AreNotEqual(GameData.Resources.Combat.SpellTargetPanel.Prompt, FirstLine(rig, -1, false),
                "the control: unarmed, the panel is no prompt");

            rig.Service.UseCombatItemForTest(0x0c);

            foreach ((int slot, bool member) in new[] { (-1, false), (0, false), (acting.PartySlot, true) }) {
                var lines = rig.Service.CombatPanelContent(slot, member).Lines;
                Assert.IsNotNull(lines, $"a panel over ({slot},{member})");
                Assert.AreEqual(1, lines.Count, "the prompt and nothing else");
                Assert.AreEqual(GameData.Resources.Combat.SpellTargetPanel.Prompt, lines[0].Text);
            }
        }

        [Test]
        public void AnArmedItemKeepsWaitingThroughAClickThatTakesNothing() {
            // The pick loop ends only on a click with a target, a click whose tile row is past 140, or Escape
            // (combatTargetingLoop @0x61a67); any other click leaves it waiting. Live with the Idol: a click on the empty
            // (2,3) and one on Rest left "Choose a target" up and Owyn ready (flags 0x01). The port disarmed.
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn();
            Combatant enemy = fight.Enemies[0];
            acting.X = 2; acting.Y = 2;
            enemy.X = 5; enemy.Y = 2;
            rig.Service.UseCombatItemForTest(0x32);   // adjacent-only: the far enemy is no target

            Assert.IsFalse(rig.Service.CastAcceptedAtCell(5, 2), "touch offers no Cast on the far enemy");
            rig.Service.ResolveCombatTargetClick(0, partyMember: false, isPrimary: true);
            rig.Service.ResolveCombatTargetClick(acting.PartySlot, partyMember: true, isPrimary: true);
            Assert.AreEqual(CombatCommandOutcome.PendingMode.TargetSelection, rig.Service.PendingModeForTest,
                "a refused click leaves the pick waiting");
            Assert.IsTrue(acting.CanAct(strict: true), "and spends nothing");
            Assert.AreEqual(CombatantFlags.None, enemy.Flags & CombatantFlags.Fleeing, "and routs nobody");

            enemy.X = 3;   // the control: orthogonally adjacent, so the same item takes him
            Assert.IsTrue(rig.Service.CastAcceptedAtCell(3, 2), "touch offers Cast on the adjacent enemy");
            rig.Service.ResolveCombatTargetClick(0, partyMember: false, isPrimary: true);
            Assert.AreEqual(CombatantFlags.Fleeing, enemy.Flags & CombatantFlags.Fleeing, "the click took him");
            Assert.IsFalse(acting.CanAct(strict: true));
        }

        // ---------------------------------------------------------------- TASK-950: the way out of an item's pick

        [Test]
        public void EscapeEndsAnItemsPick_NothingIsTaken_AndTheTurnIsSpent() {
            // combatTargetingLoop ends on menuResult == 1, Escape's scancode (@0x61a67), with
            // no target, so resume_dispatch returns before inventory_consumeOneOfKind (combat_arena_resume_dispatch @0x61b6c) and
            // case 22 then clears combatStatus_mayAct (combat_arena_show_message_by_id @0x61f79).
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn();
            Combatant enemy = fight.Enemies[0];
            rig.Service.UseCombatItemForTest(0x0c);
            Assert.AreEqual(CombatCommandOutcome.PendingMode.TargetSelection, rig.Service.PendingModeForTest);
            Assert.IsTrue(acting.CanAct(strict: true), "the control: armed, the turn is still his");

            rig.Service.OnCombatCommandForTest(CombatCommands.Command.Escape, CombatCommands.EscapeId);

            Assert.AreEqual(CombatCommandOutcome.PendingMode.None, rig.Service.PendingModeForTest, "Escape ends the pick");
            Assert.IsFalse(acting.CanAct(strict: true), "and the turn is spent");
            Assert.IsFalse(enemy.IsDead, "on nobody");
            Assert.AreNotEqual(SpellTargetPanel.Prompt, FirstLine(rig, 0, false), "and the item's prompt is gone");
        }

        [Test]
        public void EscapeDropsAnArmedSpell_AndTheTurnGoesOn() {
            // Case 1 of the command switch: an armed spell (spell_result != -1) is dropped and the loop goes on with
            // the same actor (combat_arena_show_message_by_id @0x61f79) -- unlike the item pick, which sits inside case 22.
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn();
            rig.Service.ArmSpellForTest(new GameData.Resources.Spells.Spell("S") {
                Name = "Flamecast", TargetingType = 0,
                Calculation = GameData.SpellCalculation.CostTimesDamage, Damage = 1, Duration = 1,
            }, 4, 5);
            Assert.AreEqual(CombatCommandOutcome.PendingMode.TargetSelection, rig.Service.PendingModeForTest);

            rig.Service.OnCombatCommandForTest(CombatCommands.Command.Escape, CombatCommands.EscapeId);

            Assert.AreEqual(CombatCommandOutcome.PendingMode.None, rig.Service.PendingModeForTest, "Escape drops the aim");
            Assert.IsTrue(acting.CanAct(strict: true), "and spends nothing");
            Assert.AreSame(acting, fight.Current);
            rig.Service.OnCombatCommandForTest(CombatCommands.Command.Escape, CombatCommands.EscapeId);
            Assert.IsTrue(acting.CanAct(strict: true), "with nothing armed, Escape does nothing");
        }

        [Test]
        public void TheHudAnswersNothingDuringAnItemsPick_ButEscape() {
            // The pick runs menu_pollInput each pass and keeps only Escape (combatTargetingLoop @0x61a67): a button, its
            // accelerator or a describe right-click gives an id the loop drops. Live (TASK-947): Rest did nothing.
            var menuObject = new UnityEngine.GameObject("CombatMenuUnderTest");
            try {
                BakAgain.UI.Combat.CombatMenu menu = menuObject.AddComponent<BakAgain.UI.Combat.CombatMenu>();
                (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn(combatMenu: () => menu);
                var issued = new List<CombatCommands.Command>();
                var described = 0;
                menu.CommandIssued += (command, _) => issued.Add(command);
                menu.HelpRequested += _ => described++;
                rig.Service.UseCombatItemForTest(0x0c);

                menu.PrimaryAction(CombatCommands.RestId);
                menu.PrimaryAction(CombatCommands.DefendId);
                menu.OnUnmatchedScancode(CombatCommands.AbortGameId);
                menu.SecondaryAction(CombatCommands.RestId);
                CollectionAssert.IsEmpty(issued, "no button answers");
                Assert.AreEqual(0, described, "nor describes itself");
                Assert.IsTrue(acting.CanAct(strict: true), "and the turn is still his");

                menu.PrimaryAction(CombatCommands.EscapeId);   // MenuLayerHost's Cancel is PrimaryAction(1)
                CollectionAssert.AreEqual(new[] { CombatCommands.Command.Escape }, issued, "Escape gets through");
                Assert.AreEqual(CombatCommandOutcome.PendingMode.None, rig.Service.PendingModeForTest,
                    "and ends the pick");
                menu.SecondaryAction(CombatCommands.RestId);
                Assert.AreEqual(1, described, "the control: after the pick the buttons answer again");
            } finally {
                UnityEngine.Object.DestroyImmediate(menuObject);
            }
        }

        [Test]
        public void ASummonItemsTilePickBlanksTheHudButtonsAndThePortrait_UntilItIsPlaced() {
            // After the pack, combat_arena_view_rstr_disp?(1) puts up cframe.scx (@0x619e5 and combat_arena_round_trans_show @0x605ec) and
            // nothing redraws the buttons or the face until case 22's combat_arena_redraw_hud_bufs?, after the
            // dispatch (combat_arena_show_message_by_id @0x61f79). The actor picks redraw them (combatTargetingLoop @0x61a67); the tile pick does not
            // (combat_pick_summon_tile @0x6758f). Live with Eliaem's Heart: blank stones, empty socket, blank parchment.
            var menuObject = new UnityEngine.GameObject("CombatMenuUnderTest");
            try {
                BakAgain.UI.Combat.CombatMenu menu = menuObject.AddComponent<BakAgain.UI.Combat.CombatMenu>();
                (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn(combatMenu: () => menu);
                rig.Service.Combat.MonsterTemplates = new Dictionary<int, GameData.Resources.Monster.MonsterStats> {
                    [0x38] = new GameData.Resources.Monster.MonsterStats("MONST56") {
                        CreatureId = 0x38,
                        Health = new GameData.Resources.Monster.StatRange { Min = 40, Max = 40 },
                        Stamina = new GameData.Resources.Monster.StatRange { Min = 20, Max = 20 },
                        Speed = new GameData.Resources.Monster.StatRange { Min = 4, Max = 4 },
                    },
                };
                (int, int) free = FreeMovableCell(rig, acting);
                var issued = 0;
                menu.CommandIssued += (_, _) => issued++;
                Assert.IsFalse(menu.IsBlank, "the control: the buttons are up");
                Assert.AreEqual(acting.ClassId, rig.Service.ActingPortraitHeadId(), "and the face");

                rig.Service.UseCombatItemForTest(0x09);

                Assert.IsTrue(menu.IsBlank, "the pick shows bare stones");
                var described = 0;
                menu.HelpRequested += _ => described++;
                menu.PrimaryAction(CombatCommands.RestId);
                menu.SecondaryAction(CombatCommands.RestId);
                Assert.AreEqual(0, issued, "which answer nothing");
                Assert.AreEqual(0, described, "nor describe themselves");
                Assert.AreEqual(-1, rig.Service.ActingPortraitHeadId(), "and no face");
                Assert.IsNull(rig.Service.CombatPanelContent(-1, false).Lines, "and an empty parchment");

                rig.Service.ResolveCombatGroundClick(rig.Service.CellCentreWorld(free.Item1, free.Item2).Value);
                Assert.IsNotNull(rig.Service.Combat.CombatantAtCell(free.Item1, free.Item2), "placed");
                Assert.IsFalse(menu.IsBlank, "the placement puts the buttons back");
                menu.PrimaryAction(CombatCommands.RestId);
                Assert.AreEqual(1, issued, "and they answer again");
            } finally {
                UnityEngine.Object.DestroyImmediate(menuObject);
            }
        }

        [Test]
        public void TheDecoysTilePickKeepsTheCastsPanel_AndTheHud() {
            // Dannon's Delusions asks for its tile inside the cast (Spell_RunAnimationEffect kind 17 ->
            // combat_summon_decoy -> combat_pick_summon_tile, @0x676f7 and Spell_RunAnimationEffect @0x6782f), which redraws no
            // panel: the turn loop's last one stays, "Choose a target" and the spell's name, drawn over a party
            // member so with no rows (combat_arena_draw_tgt_info_hud @0x60a71). Live, Owyn on himself: that panel, the buttons and the
            // face, through the pick. The port's panel was blank.
            var menuObject = new UnityEngine.GameObject("CombatMenuUnderTest");
            try {
                BakAgain.UI.Combat.CombatMenu menu = menuObject.AddComponent<BakAgain.UI.Combat.CombatMenu>();
                (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn(combatMenu: () => menu);
                (int, int) free = FreeMovableCell(rig, acting);
                rig.Service.ArmSpellForTest(new GameData.Resources.Spells.Spell("S") {
                    Name = "Dannon's Delusions", TargetingType = 3,
                    Calculation = GameData.SpellCalculation.CostTimesDamage, Damage = 1, Duration = 1,
                }, GameData.Resources.Spells.SpellIds.DannonsDelusions, 5);
                int stamina = acting.Stamina;
                Assert.GreaterOrEqual(stamina, 5, "the fixture's caster can pay from stamina");
                rig.Service.ResolveCombatTargetClick(acting.PartySlot, partyMember: true, isPrimary: true);
                Assert.IsTrue(acting.CanAct(strict: true), "the control: the cast waits for its tile");
                // The bill is the resolve's tail, after Spell_RunAnimationEffect has placed the decoy
                // (Cast_Spell @0x6850c): live, Owyn read 40 through the pick and 35 after it.
                Assert.AreEqual(stamina, acting.Stamina, "nothing is billed during the tile pick");

                var lines = rig.Service.CombatPanelContent(-1, false).Lines;
                Assert.IsNotNull(lines, "the cast's panel stays up");
                CollectionAssert.AreEqual(
                    new[] { GameData.Resources.Combat.SpellTargetPanel.Prompt, "Dannon's Delusions" },
                    System.Linq.Enumerable.Select(lines, l => l.Text));
                Assert.IsFalse(menu.IsBlank, "the buttons stay");
                Assert.AreEqual(acting.ClassId, rig.Service.ActingPortraitHeadId(), "and the face");
                // ...but the tile pick drops what the menu returns (combat_pick_summon_tile @0x6758f), Escape too (TASK-950).
                var issued = 0;
                menu.CommandIssued += (_, _) => issued++;
                menu.PrimaryAction(CombatCommands.RestId);
                menu.PrimaryAction(CombatCommands.EscapeId);
                Assert.IsTrue(acting.CanAct(strict: true), "Rest and Escape spend nothing during the tile pick");
                Assert.AreEqual(1, issued, "only Escape reaches the fight, which ignores it here");

                rig.Service.ResolveCombatGroundClick(rig.Service.CellCentreWorld(free.Item1, free.Item2).Value);
                Assert.IsFalse(acting.CanAct(strict: true), "the placement spends the turn");
                Assert.AreEqual(stamina - 5, acting.Stamina, "and bills the cast");
            } finally {
                UnityEngine.Object.DestroyImmediate(menuObject);
            }
        }

        [Test]
        public void ASpellWithNoTileToPickIsBilledByTheClickThatCastsIt() {
            // The control for the decoy's late bill: every cast is billed at Cast_Spell's tail
            // (Cast_Spell @0x6850c), which for a spell with no tile pick inside is the click that cast it.
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn();
            rig.Service.ArmSpellForTest(new GameData.Resources.Spells.Spell("S") {
                Name = "Skin of the Dragon", TargetingType = 3,
                Calculation = GameData.SpellCalculation.NonCostRelated,
            }, GameData.Resources.Spells.SpellIds.SkinOfTheDragon, 5);
            int stamina = acting.Stamina;
            Assert.GreaterOrEqual(stamina, 5, "the fixture's caster can pay from stamina");
            rig.Service.ResolveCombatTargetClick(acting.PartySlot, partyMember: true, isPrimary: true);
            Assert.IsFalse(acting.CanAct(strict: true), "the click casts and spends the turn");
            Assert.AreEqual(stamina - 5, acting.Stamina, "and bills the cast");
        }

        [Test]
        public void BlackNimbusMarksACrystalInCyan_AndAnEmptyCellIsNeitherMarkedNorCastAt() {
            // Type 8 takes a cell whose grid combatant is a crystal, type 7 or 8 (combat_arena_disp_spell_action @0x62360);
            // anywhere else is invalid, stateA -1 and move cost 1000 (combat_arena_disp_spell_action @0x62360), so no marker and
            // the click is not acted on (combat_arena_resolve_menu_action @0x626ca). Over a crystal the click casts with no actor
            // (combat_arena_resolve_menu_action @0x626ca).
            var traps = new TrapData("TRAPS.DAT");
            var record = new TrapEncounter { Index = (int)EncounterNumber };
            record.Elements.Add(new TrapElement { Type = (int)TrapElementType.RedCrystal, GridX = 1, GridY = 8 });
            traps.Encounters.Add(record);
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn(traps);
            Assert.IsNotNull(rig.Service.Combat.Puzzle?.ElementAt(1, 8), "the fixture's crystal is on the field");
            (int, int) free = FreeMovableCell(rig, acting);
            rig.Service.ArmSpellForTest(new GameData.Resources.Spells.Spell("S") {
                Name = "Black Nimbus", TargetingType = 8,
                Calculation = GameData.SpellCalculation.NonCostRelated,
            }, GameData.Resources.Spells.SpellIds.BlackNimbus, 5);

            rig.Service.CursorCell = (1, 8);
            Assert.AreEqual(4, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.AimCell), "the crystal is marked cyan");
            Assert.IsTrue(rig.Service.CastAcceptedAtCell(1, 8));
            rig.Service.CursorCell = free;
            Assert.AreEqual(0, Edges(rig, BakAgain.World.Encounters.ArenaOverlayKind.AimCell), "an empty cell is not");
            Assert.IsFalse(rig.Service.CastAcceptedAtCell(free.Item1, free.Item2), "touch offers no Cast there");

            rig.Service.ResolveCombatGroundClick(rig.Service.CellCentreWorld(free.Item1, free.Item2).Value);
            Assert.IsTrue(acting.CanAct(strict: true), "the click on the empty cell casts nothing");
            Assert.AreEqual(CombatCommandOutcome.PendingMode.TargetSelection, rig.Service.PendingModeForTest,
                "and the spell stays armed");
            rig.Service.ResolveCombatGroundClick(rig.Service.CellCentreWorld(1, 8).Value);
            Assert.IsFalse(acting.CanAct(strict: true), "the control: the click on the crystal casts");
        }

        [Test]
        public void AClickOnAnAdjacentDiamondPushesIt() {
            // The move map's dry walk counts an adjacent pushable as reached: moveCombatActorTowardTarget
            // jumps to its success exit on terrain 5 when the target is adjacent and the walk is the dry
            // one (moveCombatActorTowardTarget @0x64bc1), so combatGrid_buildReachAndFireMap marks the cell and the click
            // moves the actor into it, shoving the diamond (TASK-1003).
            var traps = new TrapData("TRAPS.DAT");
            var record = new TrapEncounter { Index = (int)EncounterNumber };
            record.Elements.Add(new TrapElement { Type = (int)TrapElementType.DiamondSolid, GridX = 3, GridY = 9 });
            traps.Encounters.Add(record);
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn(traps);
            Assert.IsNull(rig.Service.Combat.CombatantAtCell(2, 9), "the fixture's (2,9) is free");
            Assert.IsNull(rig.Service.Combat.CombatantAtCell(4, 9), "and so is the diamond's landing cell");
            acting.X = 2; acting.Y = 9;

            Assert.IsTrue(rig.Service.MoveAcceptedAtCell(3, 9), "the diamond's cell is a move");
            rig.Service.ResolveCombatGroundClick(rig.Service.CellCentreWorld(3, 9).Value);

            Assert.AreEqual((3, 9), (acting.X, acting.Y), "the actor stepped into the diamond's cell");
            Assert.IsNotNull(rig.Service.Combat.Puzzle.ElementAt(4, 9), "and shoved the diamond on");
        }

        [Test]
        public void HoveringAnAdjacentDiamondSaysItWillBePushed() {
            // UI_DisplayObjectWillBePushed replaces the stats panel over a terrain-5 cell the acting
            // member can move to (runCombatEncounter @0x62aaa; TASK-1244).
            var traps = new TrapData("TRAPS.DAT");
            var record = new TrapEncounter { Index = (int)EncounterNumber };
            record.Elements.Add(new TrapElement { Type = (int)TrapElementType.DiamondSolid, GridX = 3, GridY = 9 });
            traps.Encounters.Add(record);
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn(traps);
            acting.X = 2; acting.Y = 9;

            rig.Service.CursorCell = (3, 9);
            var over = rig.Service.CombatPanelContent(-1, false).Lines;
            Assert.AreEqual(TrapPushPanel.ObjectPushed, over?[0].Text);
            Assert.AreEqual("Object will be pushed.", over?[0].Text);
            rig.Service.CursorCell = FreeMovableCell(rig, acting);
            var away = rig.Service.CombatPanelContent(-1, false).Lines;
            Assert.IsFalse(away != null && away.Count > 0 && away[0].Text == TrapPushPanel.ObjectPushed,
                "the control: a plain cell shows the usual panel");
        }

        [Test]
        public void AShoveIntoABlockedCellSaysPathIsBlocked() {
            // The dry walk counts the adjacent diamond as reached, so the click goes through; the real
            // walk's shove then fails on the second diamond and steps back (moveCombatActorTowardTarget @0x64bc1; TASK-1244).
            var traps = new TrapData("TRAPS.DAT");
            var record = new TrapEncounter { Index = (int)EncounterNumber };
            record.Elements.Add(new TrapElement { Type = (int)TrapElementType.DiamondSolid, GridX = 3, GridY = 9 });
            record.Elements.Add(new TrapElement { Type = (int)TrapElementType.DiamondSolid, GridX = 4, GridY = 9 });
            traps.Encounters.Add(record);
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn(traps);
            acting.X = 2; acting.Y = 9;
            Assert.IsTrue(rig.Service.MoveAcceptedAtCell(3, 9), "the click on the first diamond is a move");

            rig.Service.ResolveCombatGroundClick(rig.Service.CellCentreWorld(3, 9).Value);
            Assert.AreEqual((2, 9), (acting.X, acting.Y), "the shove was refused");
            Assert.AreEqual(TrapPushPanel.PathBlocked, rig.Service.CombatPanelContent(-1, false).Lines?[0].Text);
            Assert.IsFalse(acting.CanAct(strict: true), "the refused move spends the turn, as in the original");

            rig.Service.ResolveCombatGroundClick(rig.Service.CellCentreWorld(3, 9).Value);
            Assert.AreNotEqual(TrapPushPanel.PathBlocked, rig.Service.CombatPanelContent(-1, false).Lines?[0].Text,
                "a click ends the message");
        }

        [Test]
        public void AFiredDiamondIsNoLongerDrawnAsAProp() {
            var traps = new TrapData("TRAPS.DAT");
            var record = new TrapEncounter { Index = (int)EncounterNumber };
            record.Elements.Add(new TrapElement { Type = (int)TrapElementType.DiamondSolid, GridX = 3, GridY = 9 });
            traps.Encounters.Add(record);
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn(traps);
            rig.Service.Combat.Puzzle.Grid.SetTerrain(4, 9, CombatTerrain.Crystal);
            acting.X = 2; acting.Y = 9;
            Assert.AreEqual(1, rig.Service.PlaceTrapProps().Count, "the control: the diamond is drawn");

            rig.Service.ResolveCombatGroundClick(rig.Service.CellCentreWorld(3, 9).Value);

            Assert.IsFalse(rig.Service.Combat.Puzzle.Elements[0].IsOnGrid, "the push fired it");
            Assert.AreEqual(0, rig.Service.PlaceTrapProps().Count, "and nothing draws it off the board");
        }

        [Test]
        public void ADiamondTwoCellsAwayIsNotAMove() {
            // The control: the success exit needs the target ADJACENT (combat_walkTargetAdjacent,
            // the original's combat_actor_walkToTargetCell @0x64e9f); further off, the dry walk stops at the diamond like any other block.
            var traps = new TrapData("TRAPS.DAT");
            var record = new TrapEncounter { Index = (int)EncounterNumber };
            record.Elements.Add(new TrapElement { Type = (int)TrapElementType.DiamondSolid, GridX = 4, GridY = 9 });
            traps.Encounters.Add(record);
            (Rig rig, CombatEncounter fight, Combatant acting) = PartyTurn(traps);
            acting.X = 2; acting.Y = 9;

            Assert.IsFalse(rig.Service.MoveAcceptedAtCell(4, 9));
        }

        /// <summary>A party member's turn, the one enemy dead on (4,3) with a body on the field.</summary>
        private static (Rig Rig, CombatEncounter Fight, Combatant Acting, Combatant Body) FightWithABody() {
            Rig rig = Build(roll: 0, start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 });
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Combatant acting = fight.Current;
            Assert.IsTrue(acting?.IsPartyMember ?? false, "the fixture needs a party member's turn");
            Combatant body = fight.Enemies[0];
            acting.X = 2; acting.Y = 2;
            body.X = 4; body.Y = 3;
            Assert.AreEqual(DeathOutcome.LeavesCorpse, rig.Service.Combat.KillForTest(body));
            return (rig, fight, acting, body);
        }

        [Test]
        public void FinalRestArmed_TheCursorFindsTheBodyOnItsCell_AndTheClickLaysItToRest() {
            // TASK-933. A death puts the body in p25pActor and clears the tile's occupant
            // (handleActorDeath @0x5f5f6 -> combat_actor_register, @0x5c6b1); type 7 alone looks there,
            // through combat_actor_encounter_at_tile (combat_arena_disp_spell_action @0x62360, @0x5c7ac), and the
            // click casts at it (combat_arena_resolve_menu_action @0x626ca). The port's pick saw only the living.
            (Rig rig, CombatEncounter fight, Combatant acting, Combatant body) = FightWithABody();
            rig.Service.ArmSpellForTest(new GameData.Resources.Spells.Spell("S") {
                Name = "Final Rest", TargetingType = 7,
                Calculation = GameData.SpellCalculation.NonCostRelated,
            }, GameData.Resources.Spells.SpellIds.FinalRest, 5);
            UnityEngine.Vector3 cell = rig.Service.CellCentreWorld(4, 3).Value;

            Assert.AreEqual(((int, bool)?)(0, false), rig.Service.CombatantAtPoint(cell),
                "the cursor over the body addresses it");
            rig.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreEqual(4, AimEdges(rig), "and the aim takes it");
            Assert.IsTrue(rig.Service.CastAcceptedAtCell(4, 3), "touch offers Cast there");

            rig.Service.ResolveCombatTargetClick(0, partyMember: false, isPrimary: true);

            Assert.IsFalse(acting.CanAct(strict: true), "the cast spent the turn");
            Assert.AreNotEqual((4, 3), (body.X, body.Y), "Final Rest took the body off the field");
        }

        [Test]
        public void WithoutFinalRestTheBodysCellReadsEmpty() {
            // The control: everything else sees the tile the death cleared (combat_actor_register @0x5c6b1), so with
            // nothing armed, or another spell armed, the cursor finds nobody there.
            (Rig rig, CombatEncounter fight, Combatant acting, Combatant body) = FightWithABody();
            UnityEngine.Vector3 cell = rig.Service.CellCentreWorld(4, 3).Value;

            Assert.IsNull(rig.Service.CombatantAtPoint(cell), "nothing armed");
            rig.Service.ArmSpellForTest(new GameData.Resources.Spells.Spell("S") { TargetingType = 1 }, 0, 5);
            Assert.IsNull(rig.Service.CombatantAtPoint(cell), "a living-target spell armed");
        }

        [Test]
        public void ASummonSpellAsksForATileLikeAnyCast_AndTheClickedTileTakesTheCreature() {
            // TASK-935. Combat action 46 leaves stateA 4 after the cast screen (combat_arena_show_message_by_id @0x61f79),
            // so the turn loop shows "Choose a target" and waits; types 5/6 take a free tile
            // (combat_arena_disp_spell_action @0x62360), and kind 6 then summons at the cursor tile with no prompt of its
            // own (Cast_Spell @0x6850c, combat_summon_creature(id, 0)). The port armed a summon spell with
            // nothing pending, so the panel kept the caster's stats.
            const int Rusalki = 56;
            Rig rig = Build(start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 });
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Combatant acting = fight.Current;
            Assert.IsTrue(acting?.IsPartyMember ?? false, "the fixture needs a party member's turn");
            rig.Service.Combat.MonsterTemplates = new Dictionary<int, GameData.Resources.Monster.MonsterStats> {
                [Rusalki] = new GameData.Resources.Monster.MonsterStats("MONST56") {
                    CreatureId = Rusalki,
                    Health = new GameData.Resources.Monster.StatRange { Min = 40, Max = 40 },
                    Stamina = new GameData.Resources.Monster.StatRange { Min = 20, Max = 20 },
                    Speed = new GameData.Resources.Monster.StatRange { Min = 4, Max = 4 },
                },
            };
            var song = new GameData.Resources.Spells.Spell("S") {
                Name = "River Song", TargetingType = 6, EffectSubject = Rusalki,
            };

            rig.Service.ArmSpellForTest(song, 16, 20);

            Assert.AreEqual(CombatCommandOutcome.PendingMode.TargetSelection, rig.Service.PendingModeForTest,
                "the summon waits for its tile as a cast waits for its target");
            var lines = rig.Service.CombatPanelContent(-1, partyMember: false).Lines;
            Assert.AreEqual(GameData.Resources.Combat.SpellTargetPanel.Prompt, lines?[0].Text,
                "the panel asks for the tile");

            UnityEngine.Vector3? tile = rig.Service.CellCentreWorld(1, 4);
            Assert.IsTrue(tile.HasValue);
            rig.Service.ResolveCombatGroundClick(tile.Value);

            Combatant conjured = System.Linq.Enumerable.LastOrDefault(fight.Party);
            Assert.AreEqual(Rusalki, conjured?.ClassId, "the clicked tile took the creature");
            Assert.AreEqual((1, 4), (conjured.X, conjured.Y));
            Assert.IsFalse(acting.CanAct(strict: true), "the cast spent the turn");
            Assert.AreEqual(CombatCommandOutcome.PendingMode.None, rig.Service.PendingModeForTest);
        }

        [Test]
        public void ASummonsCellNamesTheSummon_AndEveryCursorArmRefusesIt() {
            // TASK-934. The cursor reads the tile's occupant (combat_actor_terr_under_cur, @0x5d155)
            // and a summon is one (combat_summon_creature @0x67655 writes its tile word). It is on the party's side
            // (combat_actor_slot_append @0x5c502), so the move/melee states refuse it as no encounter actor
            // (combat_arena_disp_spell_action @0x62360) and a ground spell refuses its tile as blocked (combat_arena_disp_spell_action @0x62360).
            // The port named it (-1, false) -- nobody -- so a summon spell clicked on it cast anyway.
            const int Rusalki = 56;
            Rig rig = Build(start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 });
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Combatant acting = fight.Current;
            Assert.IsTrue(acting?.IsPartyMember ?? false, "the fixture needs a party member's turn");
            rig.Service.Combat.MonsterTemplates = new Dictionary<int, GameData.Resources.Monster.MonsterStats> {
                [Rusalki] = new GameData.Resources.Monster.MonsterStats("MONST56") {
                    CreatureId = Rusalki,
                    Health = new GameData.Resources.Monster.StatRange { Min = 40, Max = 40 },
                    Stamina = new GameData.Resources.Monster.StatRange { Min = 20, Max = 20 },
                    Speed = new GameData.Resources.Monster.StatRange { Min = 4, Max = 4 },
                },
            };
            Combatant summon = rig.Service.Combat.Summon(Rusalki, 1, 4);
            Assert.IsNotNull(summon);
            acting.X = 1; acting.Y = 3;   // orthogonally next to it, well within reach

            (int RosterSlot, bool PartyMember)? picked =
                rig.Service.CombatantAtPoint(rig.Service.CellCentreWorld(1, 4).Value);
            Assert.IsTrue(picked.HasValue, "somebody stands there");
            Assert.AreSame(summon, rig.Service.CombatantFor(picked.Value.RosterSlot, picked.Value.PartyMember),
                "the cursor names the summon");
            Assert.IsTrue(picked.Value.PartyMember, "on the party's side");
            Assert.AreEqual(((int, bool)?)(0, false),
                rig.Service.CombatantAtPoint(rig.Service.CellCentreWorld(fight.Enemies[0].X, fight.Enemies[0].Y).Value),
                "the control: an enemy keeps its own identity");

            // Nothing armed: the acting member's stats (no melee preview), and a click strikes nothing.
            string stats = rig.Service.CombatPanelContent(-1, partyMember: false).Lines?[0].Text;
            Assert.AreEqual(stats,
                rig.Service.CombatPanelContent(picked.Value.RosterSlot, picked.Value.PartyMember).Lines?[0].Text,
                "no melee preview over the summon");
            int health = summon.Health;
            rig.Service.ResolveCombatTargetClick(picked.Value.RosterSlot, picked.Value.PartyMember, isPrimary: true);
            Assert.AreEqual(health, summon.Health, "nobody struck it");
            Assert.IsTrue(acting.CanAct(strict: true), "and the turn is kept");

            // A summon spell armed: the creature's tile is taken, so the click is refused and the
            // spell stays armed; a free tile is the control.
            rig.Service.ArmSpellForTest(new GameData.Resources.Spells.Spell("S") {
                Name = "River Song", TargetingType = 6, EffectSubject = Rusalki,
            }, 16, 20);
            Assert.IsFalse(rig.Service.CastAcceptedAtCell(1, 4), "touch offers no Cast on it");
            Assert.IsTrue(rig.Service.CastAcceptedAtCell(0, 4), "the control: a free tile takes it");
            int sides = fight.Party.Count;
            rig.Service.ResolveCombatTargetClick(picked.Value.RosterSlot, picked.Value.PartyMember, isPrimary: true);
            Assert.IsTrue(acting.CanAct(strict: true), "the occupied tile refused the cast");
            Assert.AreEqual(sides, fight.Party.Count, "nothing more was conjured");
            Assert.AreEqual(CombatCommandOutcome.PendingMode.TargetSelection, rig.Service.PendingModeForTest,
                "the spell stays armed");
        }

        [Test]
        public void AClickTheArmedAimRefusesIsIgnored_TheTurnIsKeptAndTheSpellStaysArmed() {
            // TASK-546. The original's cursor marks a refused cell with move cost 1000, and case 4 acts
            // on a click only below that (combat_arena_resolve_menu_action @0x626ca): the prompt stays up and nothing is spent.
            // The port used to drop back to movement, which closed the shoot menu and disarmed the spell.
            Rig rig = Build();
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Combatant acting = fight.Current;
            Assert.IsNotNull(acting, "the fixture needs a party member's turn");
            Assert.IsTrue(acting.IsPartyMember, "the fixture needs a party member's turn");
            int livingActorAim = System.Linq.Enumerable.First(System.Linq.Enumerable.Range(0, 9),
                t => GameData.Resources.Spells.SpellTargetingRules.AimOf(t)
                    == GameData.Resources.Spells.SpellTargetingRules.Aim.LivingActor);
            rig.Service.ArmSpellForTest(
                new GameData.Resources.Spells.Spell("S") { TargetingType = livingActorAim }, 0, 5);

            rig.Service.ResolveCombatTargetClick(acting.PartySlot, partyMember: true, isPrimary: true);

            Assert.IsTrue(acting.CanAct(strict: true), "a refused click spends nothing");
            rig.Service.CombatPanelContent(0, partyMember: false);
            Assert.AreSame(fight.Enemies[0], acting.Target,
                "the spell is still armed, so pointing at the enemy still aims it");
        }

        [Test]
        public void WhileTheAssessmentIsUp_TheParchmentKeepsTheInspectorsStats_NotTheMeleePreview() {
            // The original's UI_assessOpponent @0x63721 plays 0x84, paints the rows and plays 0x85 inside the inspect click;
            // the turn loop does not run, so the HUD keeps what case 47's stateA = 3 left there --
            // the acting member's stats (TASK-743). Measured in the zone-1 ambush.
            Rig rig = Build();
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Assert.IsTrue(fight.Current?.IsPartyMember ?? false, "the fixture needs a party member's turn");
            Combatant enemy = fight.Enemies[0];
            fight.Current.X = enemy.X - 1;
            fight.Current.Y = enemy.Y;
            var stats = rig.Service.CombatPanelContent(-1, partyMember: false);
            Assert.IsNotNull(stats.Lines, "the control: the acting member's stats are the default panel");
            CollectionAssert.AreNotEqual(stats.Lines, rig.Service.CombatPanelContent(0, partyMember: false).Lines,
                "the control: hovering the adjacent enemy normally shows the melee preview");

            rig.Service.AssessingForTest = true;

            CollectionAssert.AreEqual(stats.Lines, rig.Service.CombatPanelContent(0, partyMember: false).Lines);
        }

        [Test]
        public void AutoResolveKeepsTheLastPartyMembersPanelThroughEnemyTurns() {
            // combat_arena_turn_loop draws the stats panel for party turns only, so the last party
            // member stays up while the monsters act (TASK-757). The port blanked panel and portrait.
            Rig rig = Build();
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            Combatant member = fight.Party[0];
            for (int i = 0; i < 8 && (fight.Current == null || fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Assert.IsFalse(fight.Current?.IsPartyMember ?? true, "the fixture needs an enemy's turn");
            Assert.AreEqual(-1, rig.Service.ActingPortraitHeadId(), "the control: no portrait on an enemy turn");

            rig.Service.AutoResolveHudForTest(member);

            Assert.AreEqual(member.ClassId, rig.Service.ActingPortraitHeadId());
            var panel = rig.Service.CombatPanelContent(-1, partyMember: false);
            Assert.IsNotNull(panel.Lines);
            Assert.IsNotEmpty(panel.Lines);
        }

        [Test]
        public void TheAssessmentPageIsTheOpeningRecordsOwnText_NoRowsAndNoMenuReserve() {
            // The original's UI_assessOpponent @0x63721 paints the rows into 0x84's page; they are not text. And 0x84 carries
            // no TextWithChoice, so its text is laid out without the menu row's reserve (TASK-742).
            var opening = new GameData.Resources.Dialog.DialogEntry {
                Text = "Locklear studied his opponent.",
                Flags = GameData.Resources.Dialog.DialogEntryFlags.SkipWait,
            };
            GameData.Resources.Dialog.DialogEntry page = HotspotService.AssessmentPage(opening);
            Assert.AreEqual(opening.Text, page.Text);
            Assert.AreEqual((GameData.Resources.Dialog.DialogEntryFlags)0, page.Flags & (
                GameData.Resources.Dialog.DialogEntryFlags.SkipWait
                | GameData.Resources.Dialog.DialogEntryFlags.TextWithChoice));
        }

        [Test]
        public void AssessmentRowsAndTheAcceptBoxSitWhereTheOriginalDrawsThem_InThePanelsSpace() {
            ShippedGameData.RequireOrIgnore(); // the game font needs the player's files
            // A row at screen VGA (70,68) inside a panel whose area starts at canonical (65,66):
            // canonical (350-65, 408-66). 0x85's ResizeDialog box is relative the same way.
            var panel = GameData.Resources.Layout.LayoutHint.PxRect(65, 66, 1470, 726);
            Assert.AreEqual((285f, 342f), HotspotService.AssessmentRowInPanel(
                new GameData.Resources.Combat.HudPanelLine("Health:", 70, 68), panel));
            // 0x85's box is VGA (259,98,38,18); its one button is laid out inside it like any
            // choice row (CreateMenuEntriesFromDialogData @0x4b1e7): w = "Accept" (29) + 10, x = 38/2 + 4 - 39/2, y = 18 - (10 + 11),
            // so the original draws Accept at VGA (263,95,39,14): x 263-301, as measured in the zone-1 ambush.
            Assert.AreEqual((263f * 5 - 65, 95f * 6 - 66, 39f * 5, 14f * 6), HotspotService.AcceptButtonInPanel(
                GameData.Resources.Layout.LayoutHint.PxRect(1295, 588, 190, 108), "Accept", panel));
        }

        [Test]
        public void ArmingInspectKeepsTheActingMembersStatsOnTheParchment() {
            // Case 47 only sets stateA = 3; with no spell chosen the turn loop keeps drawing
            // UI_show_healthStaminaSpeedStrength(pCurrentActor) (combat_arena_show_message_by_id @0x61f79 and runCombatEncounter @0x62aaa).
            // Measured in the zone-1 ambush: the original kept Locklear's stats, the port blanked them.
            Rig rig = Build();
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Assert.IsTrue(fight.Current?.IsPartyMember ?? false, "the fixture needs a party member's turn");

            rig.Service.OnCombatCommandForTest(CombatCommands.Command.Inspect, CombatCommands.InspectId);
            Assert.AreEqual(CombatCommandOutcome.PendingMode.InspectTarget, rig.Service.PendingModeForTest,
                "the control: Inspect really is armed");

            var panel = rig.Service.CombatPanelContent(-1, partyMember: false);
            Assert.IsNotNull(panel.Lines, "the stats stay up while an enemy is being picked");
            Assert.IsNotEmpty(panel.Lines);
        }

        /// <summary>
        /// <b>Spending a turn leaves NOTHING armed</b> — the other half of the rule TASK-546 kept.
        /// </summary>
        /// <remarks>
        /// TASK-546 made a refused click deliberately keep the aim, which is what the original does.
        /// The missing half was the disarm when a turn is later spent, and without it a Shoot armed
        /// and then refused (no quarrels, or an enemy adjacent — <c>CombatCapability.RangeIsClear</c>)
        /// stayed armed for the REST OF THE FIGHT. Because <c>_pendingCombatMode</c> gates BOTH
        /// resolve-clicks, the arena then half-dies: <c>ResolveCombatGroundClick</c> returns at its
        /// <c>TargetSelection</c> guard so nobody can move, and <c>ResolveCombatTargetClick</c> never
        /// reaches <c>ResolveUnarmedClick</c> so nobody can melee — both silently, spending no
        /// stamina. Found driving <c>def_comb:91</c> on 2026-09-17: three of four enemies dead, a
        /// party at full health, and the fight could not be finished (TASK-572).
        ///
        /// <para><c>CombatCommandOutcome.SpendsTheTurn</c> was already covered — the PREDICATE had
        /// tests and its CONSEQUENCE had none, which is how a documented invariant went unheld.</para>
        /// </remarks>
        [TestCase(CombatCommands.Command.Defend, CombatCommands.DefendId)]
        [TestCase(CombatCommands.Command.Rest, CombatCommands.RestId)]
        public void SpendingTheTurnDisarmsWhateverWasStillPending(
            CombatCommands.Command command, int actionId) {
            Rig rig = Build();
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Combatant acting = fight.Current;
            Assert.IsNotNull(acting, "the fixture needs a party member's turn");
            Assert.IsTrue(acting.IsPartyMember, "the fixture needs a party member's turn");

            int livingActorAim = System.Linq.Enumerable.First(System.Linq.Enumerable.Range(0, 9),
                t => GameData.Resources.Spells.SpellTargetingRules.AimOf(t)
                    == GameData.Resources.Spells.SpellTargetingRules.Aim.LivingActor);
            rig.Service.ArmSpellForTest(
                new GameData.Resources.Spells.Spell("S") { TargetingType = livingActorAim }, 0, 5);

            // The control. Without it this passes against a fixture that was never armed, which is
            // the way a disarm test flatters itself.
            Assert.AreEqual(CombatCommandOutcome.PendingMode.TargetSelection,
                rig.Service.PendingModeForTest, "the fixture must really be armed first");

            rig.Service.OnCombatCommandForTest(command, actionId);

            Assert.AreEqual(CombatCommandOutcome.PendingMode.None, rig.Service.PendingModeForTest,
                $"{command} spends the turn, so it must leave nothing armed");
        }

        /// <summary>
        /// A cast or a shot on a target is drawn by ONE redraw. The arm redrew the arena and then the
        /// turn's own refresh redrew it again; the second rebuilt the sprites while the first had just
        /// started the shooter's pose, so the pose was cut after a frame and the bolt left early
        /// (TASK-1124 #10, measured: pose 336-470 ms of ~865). The original renders once per loop
        /// pass (runCombatEncounter @0x62aaa).
        /// </summary>
        /// <summary>
        /// A death the arena has not drawn yet is drawn before the fight's outcome line. A poison tick
        /// in the advance can make the last kill after the turn's redraw (combat_arena_actor_poison_tick @0x5f5be -> 226, the
        /// blocking fall); the port ended the fight over a combatant still standing (TASK-1125 #4).
        /// </summary>
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator AnUndrawnDeathIsDrawnBeforeTheFightEnds() {
            var menuObject = new UnityEngine.GameObject("CombatMenuUnderTest");
            try {
                BakAgain.UI.Combat.CombatMenu menu = menuObject.AddComponent<BakAgain.UI.Combat.CombatMenu>();
                var events = new List<string>();
                Rig rig = Build(combatMenu: () => menu, redrawArena: () => events.Add("redraw"));
                Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
                CombatEncounter fight = rig.Service.Combat.Encounter;
                foreach (Combatant enemy in fight.Enemies) {
                    fight.Kill(enemy);   // as a poison tick in the advance does, after the last redraw
                }
                events.Clear();

                typeof(HotspotService).GetMethod("SettleTurnAsync",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .Invoke(rig.Service, new object[] { false });
                for (int i = 0; i < 30 && rig.Service.Combat.InCombat; i++) {
                    yield return null;
                }

                Assert.IsFalse(rig.Service.Combat.InCombat, "the control: the fight ended");
                CollectionAssert.AreEqual(new[] { "redraw" }, events, "the body was drawn first");
            } finally {
                UnityEngine.Object.DestroyImmediate(menuObject);
            }
        }

        /// <summary>
        /// The last enemy routing off the field runs off before the fight ends: its run-off plays on
        /// a redraw, and the quiet removal marks no fall to show (TASK-1159, release review 0.8.4).
        /// </summary>
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator ALastEnemyThatRanOffIsDrawnBeforeTheFightEnds() {
            var menuObject = new UnityEngine.GameObject("CombatMenuUnderTest");
            try {
                BakAgain.UI.Combat.CombatMenu menu = menuObject.AddComponent<BakAgain.UI.Combat.CombatMenu>();
                var events = new List<string>();
                Rig rig = Build(combatMenu: () => menu, redrawArena: () => events.Add("redraw"));
                Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
                CombatEncounter fight = rig.Service.Combat.Encounter;
                foreach (Combatant enemy in fight.Enemies) {
                    fight.Kill(enemy, playAnimation: false);   // reached the edge
                    enemy.RunOffPending = true;
                }
                events.Clear();

                typeof(HotspotService).GetMethod("SettleTurnAsync",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .Invoke(rig.Service, new object[] { false });
                for (int i = 0; i < 30 && rig.Service.Combat.InCombat; i++) {
                    yield return null;
                }

                Assert.IsFalse(rig.Service.Combat.InCombat, "the control: the fight ended");
                CollectionAssert.AreEqual(new[] { "redraw" }, events, "the run-off was drawn first");
            } finally {
                UnityEngine.Object.DestroyImmediate(menuObject);
            }
        }

        [Test]
        public void ACastOnATargetRedrawsTheArenaOnce() {
            int redraws = 0;
            Rig rig = Build(redrawArena: () => redraws++);
            Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
            CombatEncounter fight = rig.Service.Combat.Encounter;
            for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
                fight.EndTurn();
                fight.PickNext();
            }
            Assert.IsTrue(fight.Current?.IsPartyMember ?? false, "the fixture needs a party member's turn");
            int livingActorAim = System.Linq.Enumerable.First(System.Linq.Enumerable.Range(0, 9),
                t => GameData.Resources.Spells.SpellTargetingRules.AimOf(t)
                    == GameData.Resources.Spells.SpellTargetingRules.Aim.LivingActor);
            rig.Service.ArmSpellForTest(
                new GameData.Resources.Spells.Spell("S") { TargetingType = livingActorAim }, 0, 5);
            redraws = 0;

            rig.Service.ResolveCombatTargetClick(0, partyMember: false, isPrimary: true);

            Assert.IsFalse(fight.Party[0].CanAct(strict: true), "the control: the cast spent the turn");
            Assert.AreEqual(1, redraws);
        }

        /// <summary>A fled Comb fight turns road travel off; a won one does not (combTrigger_phase2 @0x7409d runs
        /// finishPartyMovementAndUpdateGate only on the flight branch; TASK-1219).</summary>
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void RoadTravelIsOffAfterAFlight_AndKeptAfterAWin(bool flee, bool travellingAfter) {
            Rig rig = Build(roll: 0);
            rig.Session.IsAutoTravelling = true;
            rig.Service.StartCombat(CombTrigger());
            if (flee) {
                rig.Service.ResolveRetreatForTest(rig.Service.Combat.Encounter.Party[0]);
            } else {
                foreach (Combatant enemy in rig.Service.Combat.Encounter.Enemies) {
                    rig.Service.Combat.Encounter.Kill(enemy);
                }
                rig.Service.EndCombatForTest();
            }
            Assert.AreEqual(travellingAfter, rig.Session.IsAutoTravelling);
        }

        /// <summary>TASK-1221: the original writes each enemy's whole combatData when the party gets
        /// away (SaveEncounterNpcsToTempGam @0x63265) and reads it back on the next fight (combatenc_load_encounter_actors @0x6306d), so a routed or
        /// poisoned enemy stays so. The port kept only Dead.</summary>
        [Test]
        public void AnEnemyRunningAndPoisonedWhenThePartyFled_IsStillBothNextFight() {
            Rig rig = Build(roll: 0);
            rig.Service.StartCombat(CombTrigger());
            Combatant enemy = rig.Service.Combat.Encounter.Enemies[0];
            const CombatantFlags kept = CombatantFlags.Fleeing | CombatantFlags.Poisoned;
            Assert.AreEqual(CombatantFlags.None, enemy.Flags & kept, "control: it starts neither");
            enemy.Flags |= kept;

            rig.Service.ResolveRetreatForTest(rig.Service.Combat.Encounter.Party[0]);
            Assert.IsNull(rig.Service.Combat.Encounter, "the party got away");
            rig.Service.StartCombat(CombTrigger());

            Assert.AreEqual(kept, rig.Service.Combat.Encounter.Enemies[0].Flags & kept);
        }

        [Test]
        public void AWONFightMarksTheEncounterFOUGHT() {
            // *** The flag the activate pass has always read and nothing ever wrote. *** Without it
            // the same ambush fires again on the party's very next step, for ever.
            Rig rig = Build();
            rig.Service.StartCombat(CombTrigger());
            Assert.AreEqual(0, FoughtFlag(rig), "nothing is marked while the fight runs");

            foreach (Combatant enemy in rig.Service.Combat.Encounter.Enemies) {
                rig.Service.Combat.Encounter.Kill(enemy);
            }
            rig.Service.EndCombatForTest();

            Assert.AreNotEqual(0, FoughtFlag(rig));
            Assert.IsTrue(rig.Service.EncounterFought(CombTrigger()),
                "and the activate pass now refuses it");
        }

        /// <summary>
        /// Forum p152: the encounter north of Harlech (0x14f, 335) re-arms when beaten, and every fight after
        /// the first was won on entry. The original saves the fight's actors when the fight ends
        /// (combatenc_teardown_encounter, @0x63454) and re-arms after it returns (combTrigger_phase2 @0x7409d,
        /// runEncounterCompletionScript); the port re-armed first and then wrote the dead back over it.
        /// </summary>
        [Test]
        public void AReArmingEncounterIsAliveAndWholeAfterItIsBeaten() {
            long rearming = 0x14f;
            Assume.That(GameData.Resources.World.EncounterCompletion.ReArmsWhenDefeated(rearming));
            Rig rig = Build(encounter: rearming);
            rig.Service.StartCombat(CombTrigger());
            foreach (Combatant enemy in rig.Service.Combat.Encounter.Enemies) {
                rig.Service.Combat.Encounter.Kill(enemy);
            }
            rig.Service.EndCombatForTest();

            Assert.IsFalse(rig.Session.RosterActorIsFlaggedDead(RosterSlot), "the monster stands again");
            ActorStat health = rig.Session.RosterStatsOf(RosterSlot)[(int)ActorAttribute.Health];
            Assert.AreEqual(health.Max, health.Base, "at full health");
        }

        [Test]
        public void AnOrdinaryEncounterStaysDeadAfterItIsBeaten() {
            Rig rig = Build();
            rig.Service.StartCombat(CombTrigger());
            foreach (Combatant enemy in rig.Service.Combat.Encounter.Enemies) {
                rig.Service.Combat.Encounter.Kill(enemy);
            }
            rig.Service.EndCombatForTest();

            Assert.IsTrue(rig.Session.RosterActorIsFlaggedDead(RosterSlot));
        }

        private sealed class OrderedDialogs : BakAgain.Tests.PlayMode.UI.Inventory.NoOpDialogs {
            public readonly List<int> Shown = new();
            public override Cysharp.Threading.Tasks.UniTask<int> ShowById(int id,
                System.Threading.CancellationToken ct = default) {
                Shown.Add(id);
                return Cysharp.Threading.Tasks.UniTask.FromResult(0);
            }
        }

        /// <summary>
        /// Encounter 0x4a's parting line comes after the fight's own line and the leave: the original
        /// plays the outcome line, tears the arena down, and only then runs the hotspot's completion
        /// (runCombatEncounter @0x62aaa, the original's combTrigger_phase2 @0x7409d, the original's runEncounterCompletionScript @0x414c8). The port played it while
        /// settling, before the outcome line (TASK-1096 row 2).
        /// </summary>
        [Test]
        public void TheSpeakingEncountersLineFollowsTheOutcomeLine() {
            var dialogs = new OrderedDialogs();
            long speaking = 0x4a;
            Rig rig = Build(dialogs: dialogs, encounter: speaking);
            rig.Service.StartCombat(CombTrigger());
            foreach (Combatant enemy in rig.Service.Combat.Encounter.Enemies) {
                rig.Service.Combat.Encounter.Kill(enemy);
            }
            rig.Service.EndCombatForTest();

            int parting = (int)GameData.Resources.World.EncounterCompletion.DialogAfterDefeat(speaking);
            Assert.AreNotEqual(0, parting, "control: 0x4a speaks");
            int at = dialogs.Shown.IndexOf(parting);
            Assert.GreaterOrEqual(at, 1, "after the fight's own line: " + string.Join(",", dialogs.Shown));
        }

        /// <summary>
        /// A creature that vanishes (classes 49/56/57) still falls first: the original plays the
        /// death run and only then takes it off the field (handleActorDeath @0x5f5f6). The arena drew no body
        /// for it at all, so it was simply gone (TASK-1100 D2). It is placed until its run starts.
        /// </summary>
        [Test]
        public void AVanishingCreatureIsDrawnUntilItsFallHasStarted() {
            Rig rig = Build(start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 },
                creature: 49);
            rig.Service.StartCombat(CombTrigger());
            Combatant foe = rig.Service.Combat.Encounter.Enemies[0];
            Assert.AreEqual(GameData.Resources.Combat.DeathOutcome.RemovedFromField,
                rig.Service.Combat.KillForTest(foe), "control: class 49 vanishes");

            bool Placed() => rig.Service.PlaceCombatants().Exists(p => !p.PartyMember && p.Downed);
            Assert.IsTrue(Placed(), "drawn, so its fall can play");
            foe.DeathShown = true;
            Assert.IsFalse(Placed(), "and gone once it has");
        }

        /// <summary>
        /// A routed monster that reached the edge is drawn STANDING until its run-off starts: the
        /// slide walks it onto the edge cell, and the original then flies it out of view
        /// (combatenc_flee_walk_and_exit_field @0x64175; TASK-1159).
        /// </summary>
        [Test]
        public void AMonsterThatRanOffIsDrawnStandingUntilItsRunOffStarts() {
            Rig rig = Build(start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 });
            rig.Service.StartCombat(CombTrigger());
            Combatant foe = rig.Service.Combat.Encounter.Enemies[0];
            rig.Service.Combat.Encounter.Kill(foe, playAnimation: false);
            foe.RunOffPending = true;

            bool Standing() => rig.Service.PlaceCombatants().Exists(p => !p.PartyMember && !p.Downed);
            Assert.IsTrue(Standing(), "drawn alive, so the slide and the run-off have a sprite");
            foe.RunOffPending = false;
            Assert.IsFalse(rig.Service.PlaceCombatants().Exists(p => !p.PartyMember), "and gone once it has run");
        }

        /// <summary>
        /// A fighter is drawn facing the way its grid facing says, whatever heading the party walked
        /// in on: the original picks arena pictures from the grid facing alone (worldRender_combatGridSprite @0x2271e).
        /// The arena is laid out on the party's exact heading, so the sprite yaw must use the same
        /// heading; flooring it to an octant drew everyone up to 45 degrees off and turned a thrust
        /// straight ahead into the side picture (TASK-1160, forum p123).
        /// </summary>
        [TestCase(0x0000)]
        [TestCase(0x1F00)]
        [TestCase(0x5800)]
        [TestCase(0xA700)]
        public void TheDrawnFacingIsTheGridFacingAtAnyPartyHeading(int heading) {
            Rig rig = Build(start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 });
            rig.Service.StartCombat(CombTrigger());
            rig.Session.Rotation = unchecked((short)heading);
            Combatant foe = rig.Service.Combat.Encounter.Enemies[0];
            const float scale = BakAgain.World.Converters.BakCoordinateConverter.WorldScale;

            for (var facing = 0; facing < 8; facing++) {
                foe.FacingOctant = facing;
                UnityEngine.Vector3 at = rig.Service.CellCentreWorld(foe.X, foe.Y).Value;
                long dx = rig.Session.PositionX - (long)(at.x * scale);
                long dy = rig.Session.PositionY - (long)(at.z * scale);
                int drawn = GameData.Resources.World.EncounterActorPose.Octant(
                    GameData.Resources.Combat.ArenaFacing.HeadingTo(dx, dy), rig.Service.ArenaSpriteYawFor(foe));

                Assert.AreEqual(facing, drawn, $"heading 0x{heading:X4}, facing {facing}");
            }
        }

        /// <summary>
        /// A wandering monster's live position is stored when a fight starts. The original does it
        /// in UnloadZone -> rgnEnc_saveActiveObjectsTileRelative (@0x7370a, @0x75993), and
        /// an underground fight's bodies are put back at the stored pose (rgnEnc_writeSlotObject @0x75a66); without
        /// it they lay where the group first spawned, round a corner in the sewers (TASK-1126).
        /// </summary>
        [Test]
        public void AWanderingMonstersLivePoseIsStoredWhenAFightStarts() {
            Rig rig = Build(start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 });
            GameData.Resources.World.EncounterObjectStates states = rig.Session.EncounterActorStates;
            Assert.IsNotNull(states, "control: the fixture has an encounter-state block");
            states.SetStateWord(0, 0, 0, GameData.Resources.World.EncounterActorSpawn.Roaming);
            states.SetPoseAt(0, 100, 200, 0);   // where it spawned

            const long originX = 640000, originY = 640000;
            var go = new UnityEngine.GameObject("roamer");
            try {
                var placed = new GameData.Resources.World.EncounterActorPlacement.Placed(
                    0, 5, originX + 5000, originY + 6000, 0x4000, roams: true)
                    .WithState(0, originX, originY, zone: rig.Session.CurrentZone);
                go.AddComponent<BakAgain.World.Encounters.RoamingActor>().Bind(placed);   // where it walked to

                rig.Service.StartCombat(CombTrigger());

                GameData.Resources.World.EncounterObjectStates.Entry e = states[0];
                Assert.AreEqual((5000, 6000, (short)0x4000), (e.WorldXOffset, e.WorldYOffset, e.Facing));
            } finally {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// A dialog that settles a fight shows it at once: rgnEnc_roamingSlotsToPlaced turns the slot into a
        /// body (rgnEnc_roamingSlotsToPlaced @0x75c1b) and renderEncounterEnemySprite reads that on the next draw, so the
        /// Nighthawk who takes poison in Cavall Run falls; the port left him standing (TASK-1170).
        /// The body lies where the actor walked to: the original leaves the drawn object in place.
        /// </summary>
        [Test]
        public void AnEncounterADialogResolvesIsRedrawnWithItsBodyWhereTheActorStood() {
            GameData.Resources.World.EncounterObjectStates.Entry? drawn = null;
            Rig rig = null;
            rig = Build(redrawEncounterActors: () => drawn = rig.Session.EncounterActorStates[0]);
            GameData.Resources.World.EncounterObjectStates states = rig.Session.EncounterActorStates;
            states.SetStateWord(0, 0, 0, GameData.Resources.World.EncounterActorSpawn.Roaming);
            states.SetPoseAt(0, 100, 200, 0);   // where it spawned
            var go = new UnityEngine.GameObject("roamer");
            try {
                var placed = new GameData.Resources.World.EncounterActorPlacement.Placed(
                    0, 5, 645000, 646000, 0x4000, roams: true)
                    .WithState(0, 640000, 640000, zone: rig.Session.CurrentZone);
                go.AddComponent<BakAgain.World.Encounters.RoamingActor>().Bind(placed);   // where it walked to

                Assert.AreEqual(1, rig.Service.ResolveEncounters(EncounterNumber));

                Assert.IsTrue(drawn.HasValue, "nothing redrew the actors");
                Assert.AreEqual((GameData.Resources.World.EncounterObjectStates.KindStanding, 5000, 6000),
                    (drawn.Value.Kind, drawn.Value.WorldXOffset, drawn.Value.WorldYOffset));
            } finally {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void AResolveThatMatchesNoEncounterDoesNotRedraw() {
            var redraws = 0;
            Rig rig = Build(redrawEncounterActors: () => redraws++);

            Assert.AreEqual(0, rig.Service.ResolveEncounters(EncounterNumber + 1));

            Assert.AreEqual(0, redraws);
        }

        [Test]
        public void AWandererLeftOverFromAnotherZoneIsNotSnapshot() {
            // A RoamingActor from the zone just left can outlive the change by a frame; its index
            // means nothing in the new zone's block (release review 0.8.4).
            Rig rig = Build(start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 });
            GameData.Resources.World.EncounterObjectStates states = rig.Session.EncounterActorStates;
            states.SetStateWord(0, 0, 0, GameData.Resources.World.EncounterActorSpawn.Roaming);
            states.SetPoseAt(0, 100, 200, 0);
            var go = new UnityEngine.GameObject("stale roamer");
            try {
                var placed = new GameData.Resources.World.EncounterActorPlacement.Placed(
                    0, 5, 645000, 646000, 0x4000, roams: true)
                    .WithState(0, 640000, 640000, zone: rig.Session.CurrentZone + 1);
                go.AddComponent<BakAgain.World.Encounters.RoamingActor>().Bind(placed);

                rig.Service.SnapshotRoamingActors();

                GameData.Resources.World.EncounterObjectStates.Entry e = states[0];
                Assert.AreEqual((100, 200), (e.WorldXOffset, e.WorldYOffset), "another zone's actor wrote here");
            } finally {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private sealed class OrderLoggingDialogs : BakAgain.Tests.PlayMode.UI.Inventory.NoOpDialogs {
            private readonly List<string> _order;
            public OrderLoggingDialogs(List<string> order) => _order = order;
            public override Cysharp.Threading.Tasks.UniTask<int> ShowById(int id,
                System.Threading.CancellationToken ct = default) {
                _order.Add("line " + id);
                return Cysharp.Threading.Tasks.UniTask.FromResult(0);
            }
        }

        /// <summary>
        /// The fight's music starts after the encounter's entry line: the original plays the line,
        /// then enters the arena, whose entry starts the combat track (combTrigger_phase2 @0x7409d,
        /// the original's combat_arena_mode_enter @0x5f2c0). The port started the music under the line (TASK-1112 row 3).
        /// </summary>
        [Test]
        public void TheFightsMusicStartsAfterTheEntryLine() {
            var order = new List<string>();
            Rig rig = Build(dialogs: new OrderLoggingDialogs(order), entryDialog: 1234, order: order);
            rig.Service.StartCombat(CombTrigger());
            CollectionAssert.AreEqual(new[] { "line 1234", "music on" }, order);
        }

        /// <summary>
        /// The fight's music plays on under its outcome line; the world's comes back once the line is
        /// done: ExecuteDialog, then combat_arena_mode_exit's audio_song_sub_1505A (runCombatEncounter @0x62aaa,
        /// 2674-2675, 169). The port swapped the music before the line (TASK-1125 #6).
        /// </summary>
        [Test]
        public void TheMusicGoesBackAfterTheOutcomeLine() {
            var order = new List<string>();
            Rig rig = Build(dialogs: new OrderLoggingDialogs(order), order: order);
            rig.Service.StartCombat(CombTrigger());
            foreach (Combatant enemy in rig.Service.Combat.Encounter.Enemies) {
                rig.Service.Combat.Encounter.Kill(enemy);
            }
            order.Clear();

            rig.Service.EndCombatForTest();

            Assert.AreEqual(2, order.Count, string.Join(", ", order));
            StringAssert.StartsWith("line ", order[0], "the line first: " + string.Join(", ", order));
            Assert.AreEqual("music off", order[1]);
        }

        [Test]
        public void AWIPEMarksNothing() {
            // Ending the fight is not winning it: IsOver() is true either way, and marking it here
            // clears an ambush the party LOST to.
            Rig rig = Build();
            rig.Service.StartCombat(CombTrigger());
            foreach (Combatant member in rig.Service.Combat.Encounter.Party) {
                rig.Service.Combat.Encounter.Kill(member);
            }
            rig.Service.EndCombatForTest();

            Assert.AreEqual(0, FoughtFlag(rig));
        }

        [Test]
        public void TheFightRemembersItsEncounterAndForgetsItAfterwards() {
            // Left set, the NEXT fight would settle this encounter instead of its own.
            Rig rig = Build();
            rig.Service.StartCombat(CombTrigger());
            foreach (Combatant enemy in rig.Service.Combat.Encounter.Enemies) {
                rig.Service.Combat.Encounter.Kill(enemy);
            }
            rig.Service.EndCombatForTest();

            Assert.AreEqual(-1, rig.Service.FightingEncounter);
        }

        [Test]
        public void TheMusicGoesBackWhenTheFightEnds() {
            // The world layer owns the track to come back to; this only says WHEN. Recorded as
            // unasserted on TASK-143 since the day it was wired.
            Rig rig = Build();
            rig.Service.StartCombat(CombTrigger());
            foreach (Combatant enemy in rig.Service.Combat.Encounter.Enemies) {
                rig.Service.Combat.Encounter.Kill(enemy);
            }
            rig.Service.EndCombatForTest();

            CollectionAssert.AreEqual(new[] { true, false }, rig.Music);
        }

        [Test]
        public void AWONFightWritesThePostEventAndTheHotspotsDONEFlag() {
            // *** BOTH USED TO BE WRITTEN WHEN THE FIGHT STARTED. *** The original writes them only
            // in the resolved branch, alongside the fought flag — see SettleEncounter.
            Rig rig = Build();
            var trigger = CombTrigger(PostEventFlag);
            rig.Service.StartCombat(trigger, HotspotIndex);

            Assert.AreEqual(0, rig.Session.GetGlobalValue(PostEventFlag) ?? 0,
                "the post event must not fire merely because a fight opened");
            Assert.AreEqual(0, rig.Session.GetGlobalValue(rig.Service.DoneFlagKey(HotspotIndex)) ?? 0);

            foreach (Combatant enemy in rig.Service.Combat.Encounter.Enemies) {
                rig.Service.Combat.Encounter.Kill(enemy);
            }
            rig.Service.EndCombatForTest();

            Assert.AreNotEqual(0, rig.Session.GetGlobalValue(PostEventFlag) ?? 0);
            Assert.AreNotEqual(0, rig.Session.GetGlobalValue(rig.Service.DoneFlagKey(HotspotIndex)) ?? 0);
        }

        [Test]
        public void ALOSTFightWritesNeither() {
            // The half that made the old timing a bug rather than a nicety: a party that is wiped
            // out set the very flag the encounter exists to guard.
            Rig rig = Build();
            rig.Service.StartCombat(CombTrigger(PostEventFlag), HotspotIndex);
            foreach (Combatant member in rig.Service.Combat.Encounter.Party) {
                rig.Service.Combat.Encounter.Kill(member);
            }
            rig.Service.EndCombatForTest();

            Assert.AreEqual(0, rig.Session.GetGlobalValue(PostEventFlag) ?? 0);
            Assert.AreEqual(0, rig.Session.GetGlobalValue(rig.Service.DoneFlagKey(HotspotIndex)) ?? 0);
        }

        [Test]
        public void WithNoHotspotIndexTheDoneWriteIsSkipped_NotAimedAtSlotZero() {
            // -1 is "the caller has none". Writing DoneFlagKey(0) instead would silently retire a
            // DIFFERENT hotspot in the same chunk.
            Rig rig = Build();
            rig.Service.StartCombat(CombTrigger(PostEventFlag));
            foreach (Combatant enemy in rig.Service.Combat.Encounter.Enemies) {
                rig.Service.Combat.Encounter.Kill(enemy);
            }
            rig.Service.EndCombatForTest();

            Assert.AreNotEqual(0, rig.Session.GetGlobalValue(PostEventFlag) ?? 0,
                "the post event still fires — it needs no index");
            Assert.AreEqual(0, rig.Session.GetGlobalValue(rig.Service.DoneFlagKey(0)) ?? 0);
        }

        [Test]
        public void AnEncounterWithNoRosterDoesNotOpenAFight() {
            // "Names nobody" is a data case, not an error — an empty arena would be worse.
            var session = new GameSession();
            session.SetActiveParty(1, new byte[] { 0 });
            session.SetActorStatsForTest(0, StatBlock());
            var rig = new Rig { Session = session };
            rig.Service = new HotspotService(null, null, session, null,
                setCombatMusic: on => rig.Music.Add(on));
            rig.Service.SetZoneForTest(Zone, comb: CombTable(EncounterNumber));

            Assert.IsFalse(rig.Service.StartCombat(CombTrigger()));
            CollectionAssert.IsEmpty(rig.Music);
        }
    

    // ---- the encounter address StartCombat hands the fight ---------------------------------------

    [Test]
    public void TheEncounterAddressComesFromTheCHUNK_notTheEncounterNumber() {
        // *** An encounter NUMBER is not a record index. *** It indexes the 700 enemy-party records;
        // the state block holds five records per ref pair. Using one as the other writes far outside
        // the block for all but the lowest-numbered encounters.
        Rig rig = Build();
        rig.Service.ActivateAtPartyPosition(0, 0);   // establishes the current chunk

        EncounterActorPersistence.RecordAddress address =
            rig.Service.EncounterAddressForTest(EncounterNumber);

        Assert.IsTrue(address.IsKnown);
        Assert.AreEqual(0, address.RecordIndex, "the only encounter trigger in the chunk is record 0");
        Assert.AreNotEqual(EncounterNumber, address.RecordIndex);
    }

    [Test]
    public void AnEncounterTheChunkDoesNotCarryHasNOAddress() {
        // rgnEnc_clearSlotObject scans the chunk's record-id list and returns without writing
        // when the id is absent. "We do not know where this goes" is an answer, not a failure.
        Rig rig = Build();
        rig.Service.ActivateAtPartyPosition(0, 0);

        Assert.IsFalse(rig.Service.EncounterAddressForTest(EncounterNumber + 1).IsKnown);
    }

    [Test]
    public void WithNoChunkEstablishedThereIsNoAddressEither() {
        // Before the party has stepped anywhere, there is no trigger list to count positions in.
        Rig rig = Build();

        Assert.IsFalse(rig.Service.EncounterAddressForTest(EncounterNumber).IsKnown);
    }

    // ---- retreat -------------------------------------------------------------------------------

    /// <summary>Records the ids shown through <c>ShowById</c> and plays the resolved line to its observer.</summary>
    private sealed class RecordingDialogs : BakAgain.UI.IDialogManager {
        public readonly List<int> Shown = new();
        public int ShowEntryCalls;
        public const string Line = "You cannot\n get away.";
        public void ClearDialog() { }
        public void LetClicksThroughPanel() { }
        public Cysharp.Threading.Tasks.UniTask ShowEntry(GameData.Resources.Dialog.DialogEntry entry,
            System.Action<UnityEngine.UIElements.VisualElement, GameData.Resources.Layout.LayoutHint> decorate,
            System.Threading.CancellationToken ct = default) => Cysharp.Threading.Tasks.UniTask.CompletedTask;
        public Cysharp.Threading.Tasks.UniTask<UnityEngine.Color[]> ResolvePaletteAsync() =>
            Cysharp.Threading.Tasks.UniTask.FromResult<UnityEngine.Color[]>(null);
        public Cysharp.Threading.Tasks.UniTask ShowEntry(GameData.Resources.Dialog.DialogEntry entry,
            System.Threading.CancellationToken ct = default) { ShowEntryCalls++; return Cysharp.Threading.Tasks.UniTask.CompletedTask; }
        public Cysharp.Threading.Tasks.UniTask ShowEntry(GameData.Resources.Dialog.DialogPlay play,
            System.Threading.CancellationToken ct = default) { ShowEntryCalls++; return Cysharp.Threading.Tasks.UniTask.CompletedTask; }
        public Cysharp.Threading.Tasks.UniTask DisplayEntry(GameData.Resources.Dialog.DialogEntry entry,
            System.Threading.CancellationToken ct = default) => Cysharp.Threading.Tasks.UniTask.CompletedTask;
        public Cysharp.Threading.Tasks.UniTask DisplayEntry(GameData.Resources.Dialog.DialogPlay play,
            System.Threading.CancellationToken ct = default) => Cysharp.Threading.Tasks.UniTask.CompletedTask;
        public Cysharp.Threading.Tasks.UniTask<UnityEngine.UIElements.VisualElement> BuildStyledBoxAsync(
            GameData.Resources.Dialog.DialogEntry entry, UnityEngine.UIElements.VisualElement host) =>
            Cysharp.Threading.Tasks.UniTask.FromResult<UnityEngine.UIElements.VisualElement>(null);
        public Cysharp.Threading.Tasks.UniTask<GameData.Resources.Dialog.DialogPlay> ResolveById(int id,
            System.Threading.CancellationToken ct = default) =>
            Cysharp.Threading.Tasks.UniTask.FromResult<GameData.Resources.Dialog.DialogPlay>(null);
        public void SetActivePalette(UnityEngine.Color[] palette) { }
        public System.Func<(string Image, string Palette)?> SceneSpeakerBackdrop { get; set; }
        public Cysharp.Threading.Tasks.UniTask<int> ShowById(int id, System.Threading.CancellationToken ct = default) {
            Shown.Add(id);
            return Cysharp.Threading.Tasks.UniTask.FromResult(-1);
        }
        public Cysharp.Threading.Tasks.UniTask<int> ShowById(int id, System.Action<GameData.Resources.Dialog.DialogPlay> onResolved,
            System.Threading.CancellationToken ct = default) {
            Shown.Add(id);
            onResolved?.Invoke(new GameData.Resources.Dialog.DialogPlay(
                new GameData.Resources.Dialog.DialogEntry { Text = Line }, null, null));
            return Cysharp.Threading.Tasks.UniTask.FromResult(-1);
        }
        public Cysharp.Threading.Tasks.UniTask<bool> ShowAcceptOrCancelById(int id, System.Threading.CancellationToken ct = default) =>
            Cysharp.Threading.Tasks.UniTask.FromResult(false);
        public Cysharp.Threading.Tasks.UniTask<bool> ShowConfirmById(int id, System.Threading.CancellationToken ct = default) =>
            Cysharp.Threading.Tasks.UniTask.FromResult(false);
        public Cysharp.Threading.Tasks.UniTask<int> ShowChoiceIndexById(int id, System.Threading.CancellationToken ct = default) =>
            Cysharp.Threading.Tasks.UniTask.FromResult(-1);
    }

    private static (bool Enhanced, bool Combat) SetEnhancedCombat(bool on) {
        var before = (BakAgain.Core.GameOptions.Enhanced,
            BakAgain.Core.GameOptions.GetFeature(BakAgain.Core.EnhancedFeature.Combat));
        BakAgain.Core.GameOptions.Enhanced = on;
        BakAgain.Core.GameOptions.SetFeature(BakAgain.Core.EnhancedFeature.Combat, on);
        return before;
    }

    private static void RestoreEnhancedCombat((bool Enhanced, bool Combat) before) {
        BakAgain.Core.GameOptions.Enhanced = before.Enhanced;
        BakAgain.Core.GameOptions.SetFeature(BakAgain.Core.EnhancedFeature.Combat, before.Combat);
    }

    [TestCase(false, CombatCommands.RetreatRefusedDialog)]
    [TestCase(true, CombatCommands.RetreatRefusedMismatchDialog)]
    public void ARefusedRetreatShowsTheSameRecordByIdAndSpendsTheTurn_AndEnhancedLogsItsLine(
        bool someoneDown, int expectedRecord) {
        var before = SetEnhancedCombat(true);
        try {
            var dialogs = new RecordingDialogs();
            Rig rig = Build(roll: 99, dialogs: dialogs);      // fails the escape roll
            rig.Service.StartCombat(CombTrigger());
            Combatant member = rig.Service.Combat.Encounter.Party[0];
            if (someoneDown) {
                member.Flags |= CombatantFlags.Dead;
            }
            member.Flags |= CombatantFlags.Ready;

            rig.Service.ResolveRetreatForTest(member);

            CollectionAssert.AreEqual(new[] { expectedRecord }, dialogs.Shown, "the same record, through ShowById");
            Assert.AreEqual(0, dialogs.ShowEntryCalls, "never the first-page-only path");
            Assert.AreEqual(0, (int)(member.Flags & CombatantFlags.Ready), "the turn is spent");
            CollectionAssert.AreEqual(new[] { "You cannot get away." }, rig.Service.Combat.Log.Last(5));
        } finally {
            RestoreEnhancedCombat(before);
        }
    }

    [Test]
    public void ClassicShowsTheSameRefusalRecordAndKeepsNoLog() {
        var before = SetEnhancedCombat(false);
        try {
            var dialogs = new RecordingDialogs();
            Rig rig = Build(roll: 99, dialogs: dialogs);
            rig.Service.StartCombat(CombTrigger());
            Combatant member = rig.Service.Combat.Encounter.Party[0];
            member.Flags |= CombatantFlags.Ready;

            rig.Service.ResolveRetreatForTest(member);

            CollectionAssert.AreEqual(new[] { CombatCommands.RetreatRefusedDialog }, dialogs.Shown);
            Assert.AreEqual(0, (int)(member.Flags & CombatantFlags.Ready));
            Assert.IsEmpty(rig.Service.Combat.Log.Last(5), "Classic keeps no log");
        } finally {
            RestoreEnhancedCombat(before);
        }
    }

    [Test]
    public void AnESCAPEEndsTheFightAndPutsTheMusicBack_butMarksNOTHING() {
        // Running away is the one outcome that leaves the encounter armed; that is the point of it.
        Rig rig = Build(roll: 0);        // beats the escape chance
        rig.Service.StartCombat(CombTrigger());
        Assert.IsTrue(rig.Service.Combat.Encounter.EscapeAllowed, "this encounter permits a retreat");
        Combatant member = rig.Service.Combat.Encounter.Party[0];

        rig.Service.ResolveRetreatForTest(member);

        Assert.AreEqual(0, FoughtFlag(rig), "a flight settles nothing");
        Assert.AreEqual(-1, rig.Service.FightingEncounter,
            "but the fight is over, so the next one cannot inherit this encounter");
        CollectionAssert.Contains(rig.Music, false);
    }

    // ---- placing the chunk's encounter actors -----------------------------------------------------

    private static Rig PlacementRig(byte health = 40, bool dead = false) {
        var session = new GameSession();
        session.SetActorStatsForTest(0, StatBlock());
        session.SetActiveParty(1, new byte[] { 0 });
        session.SetRosterActorForTest(RosterSlot, MonsterBlock(health), 12, gridX: 5, gridY: 5, dead: dead);
        session.SetEncounterRosterForTest((int)EncounterNumber, new short[] { RosterSlot });
        session.PositionX = (int)WorldPlacement.CornerOf(2, 0);
        session.PositionY = (int)WorldPlacement.CornerOf(3, 0);

        var rig = new Rig { Session = session };
        rig.Service = new HotspotService(null, null, session, null, random: _ => 0);
        rig.Service.SetZoneForTest(Zone,
            // The chunk key is the party's TILE — registering at (0,0) with the party at (2,3)
            // finds nothing, and "nothing placed" then looks like a placement bug.
            byChunk: new Dictionary<(int x, int y), List<TileEventTrigger>> {
                [(2, 3)] = new List<TileEventTrigger> { CombTrigger() },
            },
            comb: CombTableWithSpawn(EncounterNumber));
        rig.Service.ActivateAtPartyPosition(session.PositionX, session.PositionY);
        return rig;
    }

    private static DefFamilyFile<DefCombEntry> CombTableWithSpawn(long encounter, bool secondSlotPastTheCount = false) =>
        new DefFamilyFile<DefCombEntry>("DEF_COMB.DAT",
            new List<DefRecord<DefCombEntry>> {
                new DefRecord<DefCombEntry> {
                    Status = 1,
                    Payload = new DefCombEntry {
                        EncounterNumber = (uint)encounter,
                        EnemySetup = new EncounterActorSetup {
                            SlotCount = 1,
                            Slots = new[] {
                                new EnemySlot {
                                    CreatureNumber = 12,
                                    PrimarySpawnX = 7000, PrimarySpawnY = 8000,
                                    PrimaryRotationZ = 0x0999,
                                },
                                // The shipped files fill all seven slots; past SlotCount they read creature 0.
                                secondSlotPastTheCount ? new EnemySlot { PrimarySpawnX = 9000, PrimarySpawnY = 9000 } : null,
                            },
                        },
                    },
                },
            });

    [Test]
    public void APENDINGActorIsPlacedAtItsAuthoredSpawnRelativeToThePartysTile() {
        Rig rig = PlacementRig();

        var placed = rig.Service.PlaceEncounterActors();

        Assert.AreEqual(1, placed.Count);
        Assert.AreEqual((int)WorldPlacement.CornerOf(2, 0) + 7000, placed[0].WorldX);
        Assert.AreEqual((int)WorldPlacement.CornerOf(3, 0) + 8000, placed[0].WorldY);
        Assert.AreEqual(12, placed[0].CreatureNumber);
        Assert.IsTrue(placed[0].Roams, "a freshly placed actor walks");
    }

    [Test]
    public void OnlyTheTemplatesOwnActorCountIsPlaced() {
        // The original's placeEncounterActors @0x75359 places j < pTmpl->slotCount (the setup's SlotCount), however many of the
        // seven roster slots are live. The port placed all seven, so slots past the count came up as
        // creature 0: never drawn (no sprite), yet in the placed list the camp check walks (TASK-1238).
        Rig rig = PlacementRig();
        rig.Session.SetRosterActorForTest(RosterSlot + 1, MonsterBlock(40), 12, gridX: 6, gridY: 5, dead: false);
        rig.Session.SetEncounterRosterForTest((int)EncounterNumber, new short[] { RosterSlot, RosterSlot + 1 });
        rig.Service.SetZoneForTest(Zone,
            byChunk: new Dictionary<(int x, int y), List<TileEventTrigger>> {
                [(2, 3)] = new List<TileEventTrigger> { CombTrigger() },
            },
            comb: CombTableWithSpawn(EncounterNumber, secondSlotPastTheCount: true));
        rig.Service.ActivateAtPartyPosition(rig.Session.PositionX, rig.Session.PositionY);

        var placed = rig.Service.PlaceEncounterActors();

        Assert.AreEqual(1, placed.Count, "SlotCount is 1");
        Assert.AreEqual(12, placed[0].CreatureNumber);
    }

    [Test]
    public void ADEADRosterActorIsNeverSeededAndSoNeverPlaced() {
        // *** DEAD IS A FLAG, NOT A HEALTH OF ZERO. *** placeEncounterActors reads the
        // combat record and tests pCombatData->combatStatus_ & combatStatus_incapacitated (placeEncounterActors @0x75359); it never looks at a stat.
        // This used to pass `health: 0` and so asserted a rule the game does not have — and the port
        // implemented that rule, which called every un-rolled monster dead and seeded nothing.
        // Measured on dir.G01/SAVE07: the original seeded three slots of the party's ref-pair and we
        // seeded none.
        Rig rig = PlacementRig(dead: true);

        CollectionAssert.IsEmpty(rig.Service.PlaceEncounterActors());
    }

    [Test]
    public void ASECONDCallReturnsTheSameListRatherThanRePlacing() {
        // *** THE PASS IS NOT IDEMPOTENT, WHICH IS WHY THE ANSWER IS CACHED. *** The seed promotes
        // pending actors to roaming and writes that back, so re-deriving finds them already placed
        // and takes their STORED pose. Before the pose was stored that was zero, which put every
        // actor at its tile's origin; the cache is what kept callers from reaching it (see
        // WalkingBackIntoAChunkFindsItsActorWhereItWasPlacedNotAtTheTileCorner for the fix).
        //
        // Found by driving the real thing: a probe called this, then the world's own draw called it
        // again, and three Moredhel warriors stacked on one spot.
        Rig rig = PlacementRig();
        var first = rig.Service.PlaceEncounterActors();

        var again = rig.Service.PlaceEncounterActors();

        Assert.AreEqual(1, again.Count);
        Assert.AreEqual(first[0].WorldX, again[0].WorldX);
        Assert.AreEqual((int)WorldPlacement.CornerOf(2, 0) + 7000, again[0].WorldX,
            "still the authored spawn, not the tile origin the second derivation would give");
    }

    [Test]
    public void MovingToANOTHERChunkRebuildsTheList() {
        // The cache is per chunk, not for the session: walking on has to place the next chunk's
        // actors, and walking back must not resurrect the previous list.
        Rig rig = PlacementRig();
        Assert.AreEqual(1, rig.Service.PlaceEncounterActors().Count);

        rig.Session.PositionX = (int)WorldPlacement.CornerOf(9, 0);
        rig.Session.PositionY = (int)WorldPlacement.CornerOf(9, 0);

        CollectionAssert.IsEmpty(rig.Service.PlaceEncounterActors(),
            "chunk (9,9) has no triggers");
    }

    [Test]
    public void WalkingBackIntoAChunkFindsItsActorWhereItWasPlacedNotAtTheTileCorner() {
        // *** A PLACED ACTOR'S POSE IS STORED, NOT JUST ITS KIND. *** The original writes each drawn
        // actor's position back into the block, relative to the party's tile, before anything
        // re-reads it (rgnEnc_saveActiveObjectsTileRelative, @0x75993; rgnEnc_savePlacedObjectsTileRelative),
        // and its own saves carry those poses. Storing only the kind left the offsets zero,
        // so the next derivation -- a chunk re-entered, a load, or an underground fight's body
        // (rgnEnc_writeSlotObject keeps the stored pose there) -- put the actor on the
        // tile's corner. Found in chapter 9: every zone-12 body lay at (704000,896000).
        Rig rig = PlacementRig();
        rig.Service.PlaceEncounterActors();
        rig.Session.PositionX = (int)WorldPlacement.CornerOf(9, 0);
        rig.Session.PositionY = (int)WorldPlacement.CornerOf(9, 0);
        rig.Service.PlaceEncounterActors();
        rig.Session.PositionX = (int)WorldPlacement.CornerOf(2, 0);
        rig.Session.PositionY = (int)WorldPlacement.CornerOf(3, 0);

        var back = rig.Service.PlaceEncounterActors();

        Assert.AreEqual(1, back.Count);
        Assert.AreEqual((int)WorldPlacement.CornerOf(2, 0) + 7000, back[0].WorldX);
        Assert.AreEqual((int)WorldPlacement.CornerOf(3, 0) + 8000, back[0].WorldY);
        Assert.AreEqual(0x0999, back[0].Facing);
    }

    [Test]
    public void WalkingOffAChunkPutsItsRoamersBackToPending() {
        // rgnEnc_savePlacedObjectsTileRelative on the chunk being left (CheckAndLoadNewTile @0x72b02, @0x7585a): a roamer
        // is owed a fresh placement, so it comes back at its template spawn with a new walk phase.
        Rig rig = PlacementRig();
        rig.Service.PlaceEncounterActors();
        int at = -1;
        for (var i = 0; i < EncounterObjectStates.EntryCount && at < 0; i++) {
            if (rig.Session.EncounterActorStates[i].Kind == EncounterObjectStates.KindRoaming) {
                at = i;
            }
        }
        Assert.GreaterOrEqual(at, 0, "the fixture places one roamer");

        rig.Service.ActivateAtPartyPosition((int)WorldPlacement.CornerOf(9, 0),
            (int)WorldPlacement.CornerOf(9, 0));

        EncounterObjectStates.Entry left = rig.Session.EncounterActorStates[at];
        Assert.AreEqual(EncounterObjectStates.KindReset, left.Kind);
        Assert.AreEqual(0, left.WorldXOffset);
    }

    [Test]
    public void ARelocationOntoAnotherChunkLeavesTheChunkItCameFrom() {
        // A teleport or zone entry inside the zone reloads the chunk's encounters at once
        // (TeleportToLocation @0x735bf -> LoadCurrentTileData), saving the one left first as a step does
        // (CheckAndLoadNewTile @0x72b02). No hotspot pass runs for it, so the leave cannot wait for one (TASK-1171).
        Rig rig = PlacementRig();
        rig.Service.PlaceEncounterActors();
        int at = RoamerEntry(rig);
        rig.Session.PositionX = (int)WorldPlacement.CornerOf(9, 0);
        rig.Session.PositionY = (int)WorldPlacement.CornerOf(9, 0);

        bool changed = rig.Service.ResyncEncounterChunk();

        Assert.IsTrue(changed);
        Assert.AreEqual(EncounterObjectStates.KindReset, rig.Session.EncounterActorStates[at].Kind);
    }

    [Test]
    public void AStepAfterARelocationDoesNotLeaveTheSameChunkAgain() {
        // A second leave would write the roamer, now owed a placement, Removed (LeaveChunk's
        // "every other kind" arm): it would never come back. The step's pass must see that the
        // relocation already left the chunk.
        Rig rig = PlacementRig();
        rig.Service.PlaceEncounterActors();
        int at = RoamerEntry(rig);
        rig.Session.PositionX = (int)WorldPlacement.CornerOf(9, 0);
        rig.Session.PositionY = (int)WorldPlacement.CornerOf(9, 0);
        rig.Service.ResyncEncounterChunk();

        rig.Service.ActivateAtPartyPosition(rig.Session.PositionX + 1600, rig.Session.PositionY);

        Assert.AreEqual(EncounterObjectStates.KindReset, rig.Session.EncounterActorStates[at].Kind);
    }

    [Test]
    public void AResyncInTheSameChunkChangesNothing() {
        Rig rig = PlacementRig();
        rig.Service.PlaceEncounterActors();
        int at = RoamerEntry(rig);

        Assert.IsFalse(rig.Service.ResyncEncounterChunk());
        Assert.AreEqual(EncounterObjectStates.KindRoaming, rig.Session.EncounterActorStates[at].Kind);
    }

    private static int RoamerEntry(Rig rig) {
        for (var i = 0; i < EncounterObjectStates.EntryCount; i++) {
            if (rig.Session.EncounterActorStates[i].Kind == EncounterObjectStates.KindRoaming) {
                return i;
            }
        }
        Assert.Fail("the fixture places one roamer");
        return -1;
    }

    [Test]
    public void AWiderTurnAngleSnapsThePartysHeadingToIt() {
        // worldMove_applyRegionChapterTransition: a grown grid stride (the TURN preference) runs
        // worldMove_alignHeadingToGrid on the party's yaw (worldMove_applyRegionChapterTransition @0x718a8) (TASK-994).
        Rig rig = PlacementRig();
        rig.Session.LastSeenGridStride = 2048;
        rig.Session.Rotation = 2048;

        rig.Service.OnStepSizeChanged(rig.Session.LastSeenStepSpeed, 4096);

        Assert.AreEqual(4096, rig.Session.Rotation);
        Assert.AreEqual(4096, rig.Session.LastSeenGridStride);
    }

    [Test]
    public void ANarrowerTurnAngleLeavesTheHeadingAlone() {
        Rig rig = PlacementRig();
        rig.Session.LastSeenGridStride = 4096;
        rig.Session.Rotation = 3000;

        rig.Service.OnStepSizeChanged(rig.Session.LastSeenStepSpeed, 1024);

        Assert.AreEqual(3000, rig.Session.Rotation, "only a grown stride aligns (worldMove_applyRegionChapterTransition @0x718a8)");
        Assert.AreEqual(1024, rig.Session.LastSeenGridStride);
    }

    [Test]
    public void AStepSizeResetReportsItselfAndTheRePlacementStoresThePoseAgain() {
        // rgnEnc_roamingSlotsToUnplaced zeroes a roamer's pose and re-places it at once (@0x75b89).
        // The true return is what makes WorldRuntime do the re-placing; before, nothing did, and a
        // fight started in the same chunk wrote its bodies from the zeroed pose.
        Rig rig = PlacementRig();
        rig.Service.PlaceEncounterActors();
        rig.Session.LastSeenStepSpeed = 400;

        Assert.IsTrue(rig.Service.OnStepSizeChanged(1600, rig.Session.LastSeenGridStride));
        var again = rig.Service.PlaceEncounterActors();

        Assert.AreEqual(1, again.Count);
        Assert.AreEqual((int)WorldPlacement.CornerOf(2, 0) + 7000, again[0].WorldX);
        int at = -1;
        for (var i = 0; i < EncounterObjectStates.EntryCount && at < 0; i++) {
            if (rig.Session.EncounterActorStates[i].Kind == EncounterObjectStates.KindRoaming) {
                at = i;
            }
        }
        Assert.GreaterOrEqual(at, 0, "the re-placement made the actor a roamer again");
        Assert.AreEqual(7000, rig.Session.EncounterActorStates[at].WorldXOffset,
            "the re-placed roamer's pose is stored again");
    }

    // ---- springing a trap ------------------------------------------------------------------------

    private const int TrapFineX = 4000;
    private const int TrapFineY = 9000;

    private static DefFamilyFile<DefTrapEntry> TrapTable(long encounter) =>
        new DefFamilyFile<DefTrapEntry>("DEF_TRAP.DAT",
            new List<DefRecord<DefTrapEntry>> {
                new DefRecord<DefTrapEntry> {
                    Status = 1,
                    Payload = new DefTrapEntry {
                        EncounterNumber = (uint)encounter,
                        LandingPrimary = new LandingPosition {
                            FineX = TrapFineX, FineY = TrapFineY, RotationZ = 0x2000,
                        },
                        LandingDir1 = Landing(1), LandingDir2 = Landing(2),
                        LandingDir4 = Landing(4), LandingDir8 = Landing(8),
                    },
                },
            });

    private static TileEventTrigger TrapTrigger() => new TileEventTrigger {
        Type = TileEventType.Trap, EntryNumber = 0,
        StartX = 0, StartY = 0, EndX = 7, EndY = 7,
    };

    // A rig whose zone carries the trap table, with the ground seam under our control.
    private static Rig TrapRig(bool room = true, int roll = 99) {
        var session = new GameSession();
        session.SetActorStatsForTest(0, StatBlock());
        session.SetActiveParty(1, new byte[] { 0 });
        session.SetRosterActorForTest(RosterSlot, MonsterBlock(), 12, gridX: 5, gridY: 5);
        session.SetEncounterRosterForTest((int)EncounterNumber, new short[] { RosterSlot });

        var rig = new Rig { Session = session };
        rig.Service = new HotspotService(null, null, session, null,
            random: _ => roll,
            setCombatMusic: on => rig.Music.Add(on),
            groundKindAt: (x, y) => room
                ? (int)GameData.Resources.World.WorldEntityType.Ground
                : -1,
            resyncCamera: () => rig.CameraResyncs++);
        rig.Service.SetZoneForTest(Zone, comb: CombTable(EncounterNumber),
            start: new GameData.Resources.Config.StartData("START.DAT") { CombatGridCellSize = 300 },
            trap: TrapTable(EncounterNumber));
        return rig;
    }

    [Test]
    public void ATrapPLACESThePartyOnItsLandingBeforeTheFight() {
        // *** THE ONE STRUCTURAL DIFFERENCE FROM AN ENCOUNTER. *** A Comb fight happens where the
        // party stands; a trap yanks them onto its own landing first.
        Rig rig = TrapRig();
        StandAt(rig, 2, 3, cellX: 20, cellY: 20);

        Assert.IsTrue(rig.Service.EnoughGroundToFight(TrapTrigger()));

        Assert.AreEqual((int)WorldPlacement.CornerOf(2, 0) + TrapFineX, rig.Session.PositionX);
        Assert.AreEqual((int)WorldPlacement.CornerOf(3, 0) + TrapFineY, rig.Session.PositionY);
        Assert.AreEqual(unchecked((short)0x2000), rig.Session.Rotation);
        Assert.AreEqual(1, rig.CameraResyncs, "and the view goes with them");
    }

    [Test]
    public void ATrapWithNoRoomPutsThePartyBACKAndDoesNotFire() {
        // The revert. Without it a refused trap leaves the party standing somewhere they never
        // walked to, with nothing having happened to explain it.
        Rig rig = TrapRig(room: false);
        StandAt(rig, 2, 3, cellX: 20, cellY: 20);
        int x = rig.Session.PositionX;
        int y = rig.Session.PositionY;
        short rotation = rig.Session.Rotation;

        Assert.IsFalse(rig.Service.EnoughGroundToFight(TrapTrigger()));

        Assert.AreEqual(x, rig.Session.PositionX);
        Assert.AreEqual(y, rig.Session.PositionY);
        Assert.AreEqual(rotation, rig.Session.Rotation);
    }

    [Test]
    public void FleeingASprungTrapMeasuresTheExitFromWhereTheyWALKEDIN() {
        // *** THE REVERT'S REAL PURPOSE. *** The original restores the pre-spring position before
        // running the outcode, so the party leaves on the side they arrived from. Measured from the
        // trap's own landing instead, the direction — and so the landing — is a different one.
        Rig rig = TrapRig(roll: 0);   // beats the escape chance, as the Comb flight tests do
        StandAt(rig, 0, 0, cellX: 3, cellY: 10);   // past the box's max-Y edge -> direction 1

        rig.Service.EnoughGroundToFight(TrapTrigger());
        // The spring moved them to cell (2.5, 5.6)-ish, which is direction 4 territory.
        rig.Service.StartCombat(TrapTrigger());
        rig.Service.ResolveRetreatForTest(rig.Service.Combat.Encounter.Party[0]);

        Assert.AreEqual(1000, rig.Session.PositionX, "direction 1's landing, not direction 4's");
        Assert.AreEqual(2000, rig.Session.PositionY);
    }

    // ---- the script hook a handful of encounters carry -------------------------------------------

    private static Rig BuildFor(long encounter) {
        var session = new GameSession();
        session.SetActorStatsForTest(0, StatBlock());
        session.SetActiveParty(1, new byte[] { 0 });
        session.SetRosterActorForTest(RosterSlot, MonsterBlock(), 12, gridX: 5, gridY: 5);
        session.SetEncounterRosterForTest((int)encounter, new short[] { RosterSlot });

        var rig = new Rig { Session = session };
        rig.Service = new HotspotService(null, null, session, null,
            setCombatMusic: on => rig.Music.Add(on));
        rig.Service.SetZoneForTest(Zone, comb: CombTable(encounter));
        return rig;
    }

    private static void Win(Rig rig) {
        rig.Service.StartCombat(CombTrigger());
        foreach (Combatant enemy in rig.Service.Combat.Encounter.Enemies) {
            rig.Service.Combat.Encounter.Kill(enemy);
        }
        rig.Service.EndCombatForTest();
    }

    [Test]
    public void BeatingTheLastOfAGroupSetsTheGroupsFlag() {
        // Encounters 0x83-0x87 earn flag 0xdb1c between them. The hook is asked on EVERY defeat,
        // because nothing knows which one is last.
        Rig rig = BuildFor(0x87);
        foreach (long already in new long[] { 0x83, 0x84, 0x85, 0x86 }) {
            rig.Session.SetGlobalValue(HotspotRules.EncounterFoughtKey(already), 1);
        }

        Assert.AreEqual(0, rig.Session.GetGlobalValue(0xdb1c) ?? 0);
        Win(rig);
        Assert.AreNotEqual(0, rig.Session.GetGlobalValue(0xdb1c) ?? 0);
    }

    [Test]
    public void BeatingAnyOtherMemberOfTheGroupSetsNothingYet() {
        // The discriminating half: with one member outstanding the flag must stay clear, or the
        // group means nothing and the first kill earns it.
        Rig rig = BuildFor(0x87);
        foreach (long already in new long[] { 0x83, 0x84, 0x85 }) {
            rig.Session.SetGlobalValue(HotspotRules.EncounterFoughtKey(already), 1);
        }

        Win(rig);

        Assert.AreEqual(0, rig.Session.GetGlobalValue(0xdb1c) ?? 0);
        Assert.AreNotEqual(0, rig.Session.GetGlobalValue(
            HotspotRules.EncounterFoughtKey(0x87)) ?? 0, "but its own flag is still written");
    }

    [Test]
    public void AnOrdinaryEncounterEarnsNoGroupFlagAtAll() {
        Rig rig = BuildFor(EncounterNumber);
        Win(rig);

        Assert.AreEqual(0, rig.Session.GetGlobalValue(0xdb1c) ?? 0);
        Assert.AreEqual(0, rig.Session.GetGlobalValue(0x1d17) ?? 0);
    }

    // ---- where a party that ran away comes out ---------------------------------------------------

    // Cell coordinates inside a tile, for a hotspot box of StartX 0, EndY 7, EndX 7, StartY 0.
    private static void StandAt(Rig rig, int tileX, int tileY, int cellX, int cellY) {
        rig.Session.PositionX = (int)WorldPlacement.CornerOf(tileX, cellX);
        rig.Session.PositionY = (int)WorldPlacement.CornerOf(tileY, cellY);
    }

    private static void Flee(Rig rig) {
        rig.Service.StartCombat(CombTrigger());
        rig.Service.ResolveRetreatForTest(rig.Service.Combat.Encounter.Party[0]);
    }

    [Test]
    public void AnEscapedRetreatMovesThePartyToTheRecordsLanding() {
        // *** RUNNING AWAY USED TO LEAVE THE PARTY WHERE THEY STOOD. *** Still on the encounter's
        // tile with the hotspot still armed, the next step walks straight back into the fight.
        Rig rig = Build(roll: 0);
        StandAt(rig, 0, 0, cellX: 3, cellY: 10);   // past the box's max-Y edge -> direction 1

        Flee(rig);

        Assert.AreEqual(1000, rig.Session.PositionX);
        Assert.AreEqual(2000, rig.Session.PositionY);
        Assert.AreEqual(unchecked((short)0x1000), rig.Session.Rotation,
            "the heading is part of the landing — without it the party faces back into the encounter");
    }

    [Test]
    public void TheLandingDependsOnWhichSideTheyFinishedOn() {
        // Four positions, four different landings. A relocation wired to one entry would pass a
        // single-position test and be wrong for three quarters of the encounters in the game.
        foreach ((int cellX, int cellY, int expected) in
                 new[] { (3, 10, 1), (0, 3, 2), (3, 0, 4), (3, 3, 8) }) {
            Rig rig = Build(roll: 0);
            StandAt(rig, 0, 0, cellX, cellY);

            Flee(rig);

            Assert.AreEqual(1000 * expected, rig.Session.PositionX,
                $"standing at cell {cellX},{cellY}");
            Assert.AreEqual(2000 * expected, rig.Session.PositionY);
        }
    }

    [Test]
    public void TheLandingIsAnOffsetInsideTheirOWNTile_NotAWorldPosition() {
        // The discriminating case: from a tile that is not the origin. Treating the stored values as
        // absolute would drop every fleeing party at the same handful of coordinates near 0,0
        // whatever map they were on.
        Rig rig = Build(roll: 0);
        StandAt(rig, 2, 3, cellX: 3, cellY: 10);   // direction 1 again

        Flee(rig);

        Assert.AreEqual((int)WorldPlacement.CornerOf(2, 0) + 1000, rig.Session.PositionX);
        Assert.AreEqual((int)WorldPlacement.CornerOf(3, 0) + 2000, rig.Session.PositionY);
    }

    [Test]
    public void TheMOVEIsPushedOutToTheCamera() {
        // *** THE PARTY MOVED AND THE VIEW DID NOT. *** The relocation writes GameSession, which is
        // the party's state and not the camera's, so without this the player stayed looking at the
        // spot they fled from until the next keypress dragged the camera along.
        Rig rig = Build(roll: 0);
        StandAt(rig, 0, 0, cellX: 3, cellY: 10);

        Flee(rig);

        Assert.AreEqual(1, rig.CameraResyncs);
    }

    [Test]
    public void AFAILEDRetreatResyncsNothingBecauseNothingMoved() {
        Rig rig = Build(roll: 99);
        StandAt(rig, 0, 0, cellX: 3, cellY: 10);

        Flee(rig);

        Assert.AreEqual(0, rig.CameraResyncs);
    }

    [Test]
    public void AFAILEDRetreatLeavesThePartyWhereTheyStood() {
        // The move belongs to the escape, not to the attempt.
        Rig rig = Build(roll: 99);
        StandAt(rig, 0, 0, cellX: 3, cellY: 10);
        int x = rig.Session.PositionX;
        int y = rig.Session.PositionY;

        Flee(rig);

        Assert.AreEqual(x, rig.Session.PositionX);
        Assert.AreEqual(y, rig.Session.PositionY);
    }

    [Test]
    public void AFAILEDRetreatLeavesTheFightRunning() {
        // The other half, and the one an uncontrolled roll hides: the encounter is still
        // remembered, nothing is marked, and the music does NOT go back.
        //
        // *** THIS TEST'S SIBLING FLAKED BEFORE THE ROLL WAS INJECTED. *** It failed one gate run
        // and passed the next with no file change in between, because the escape is a d100 against
        // a small chance and nothing was controlling it.
        Rig rig = Build(roll: 99);       // fails the escape chance
        rig.Service.StartCombat(CombTrigger());
        Combatant member = rig.Service.Combat.Encounter.Party[0];

        rig.Service.ResolveRetreatForTest(member);

        Assert.AreEqual(EncounterNumber, rig.Service.FightingEncounter);
        Assert.AreEqual(0, FoughtFlag(rig));
        CollectionAssert.DoesNotContain(rig.Music, false);
    }
    /// <summary>
    /// A CORPSE CANNOT SWING, AND CANNOT BE WALKED BY A CLICK. (TASK-562)
    /// </summary>
    /// <remarks>
    /// <b>The dead actor keeping Ready is faithful</b> -- the original's kill sets combatStatus_incapacitated and
    /// leaves combatStatus_mayAct alone (handleActorDeath @0x5f5f6), exactly as <c>CombatEncounter.Kill</c> does.
    /// The original refuses at the point the ACTING actor is chosen: a dead <c>pCurrentActor</c>
    /// never becomes <c>pActingActor</c> (combat_actor_pick_next @0x5e209). <c>ResolveCombatTargetClick</c> is
    /// where our architecture reaches that same predicate, and it was the one of three sibling
    /// handlers that did not.
    ///
    /// <para>Found live in the chapter-1 <c>def_trap:1</c> fight: a member killed by crystal ground
    /// read <c>hp0 sta0 Ready, Dead, Knockback</c>, stayed Current, and two melee clicks were
    /// ACCEPTED -- the second moved the body from (2,3) to (2,4). The cell assertion below is that
    /// symptom, not a proxy for it.</para>
    /// </remarks>
    [Test]
    public void ADeadActingCombatantCannotMeleeClick_AndIsNotWalkedByTheAttempt() {
        Rig rig = Build();
        Assert.IsTrue(rig.Service.StartCombat(CombTrigger()));
        CombatEncounter fight = rig.Service.Combat.Encounter;
        for (int i = 0; i < 4 && (fight.Current == null || !fight.Current.IsPartyMember); i++) {
            fight.EndTurn();
            fight.PickNext();
        }
        Combatant acting = fight.Current;
        Assert.IsNotNull(acting, "the fixture needs a party member's turn");
        Assert.IsTrue(acting.IsPartyMember, "the fixture needs a party member's turn");

        // Killed the way the crystal ground kills -- through the encounter's own Kill, so the flags
        // are whatever production would really leave behind rather than a hand-set pair.
        fight.Kill(acting, playAnimation: true, grid: rig.Service.Combat.Grid);
        Assert.IsTrue(acting.IsDead);
        Assert.AreSame(acting, fight.Current,
            "the fixture depends on the corpse still being Current -- that is the reported state, "
            + "and it is what the original does too");
        (int x, int y) = (acting.X, acting.Y);

        // Nothing armed, so this is the melee arm: the exact click that walked the body.
        rig.Service.ResolveCombatTargetClick(0, partyMember: false, isPrimary: true);

        Assert.AreEqual(x, acting.X, "a dead actor must not be walked by a melee click");
        Assert.AreEqual(y, acting.Y, "a dead actor must not be walked by a melee click");
    }
}
}
