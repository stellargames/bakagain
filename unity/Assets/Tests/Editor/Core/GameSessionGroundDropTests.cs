namespace BakAgain.Tests.Editor.Core {
    using BakAgain.Core;
    using GameData.Resources.Data;
    using GameData.Resources.Inventory;
    using NUnit.Framework;
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// The session half of the discard-to-ground path (task-47): resolving where a dropped item
    /// goes, and keeping the location index honest as pool slots are claimed and released.
    /// </summary>
    [BakAgain.Tests.TestSupport.CheckExpectedLog]
    [TestFixture]
    public class GameSessionGroundDropTests {
        private const SaveGameContainerDataType PoolFlags =
            SaveGameContainerDataType.Timestamp | SaveGameContainerDataType.SelfSpawn;

        // A parked pool record, exactly as every travel zone ships them: zone 255, (0,0),
        // capacity 20, chapter band 0..10, timestamp + self-spawn set.
        private static SaveGameContainerData FreeSlot() =>
            new SaveGameContainerData(
                new SaveGameContainerLocationData(zone: 255, minChapter: 0, maxChapter: 10,
                    worldItemId: 0, x: 0, y: 0, actorNumber: 0),
                SaveGameContainerType.Free, numberOfItems: 0, capacity: 20, dataTypes: PoolFlags,
                items: new SaveGameInventoryItemData[20],
                lockData: null, dialogData: null, shopData: null, encounterData: null,
                timestamp: 0, globalStateIndex: null);

        private static SaveGameContainerData Chest(int x, int y) =>
            new SaveGameContainerData(
                new SaveGameContainerLocationData(zone: 3, minChapter: 1, maxChapter: 9,
                    worldItemId: 91, x: x, y: y, actorNumber: 0),
                SaveGameContainerType.Chest, numberOfItems: 0, capacity: 6, dataTypes: 0,
                items: new SaveGameInventoryItemData[6],
                lockData: null, dialogData: null, shopData: null, encounterData: null,
                timestamp: null, globalStateIndex: null);

        private static GameSession SessionWith(params SaveGameContainerData[] zone3) {
            var session = new GameSession();
            session.SetZoneContainersForTest(new SaveGameZoneContainerStateData(new[] {
                new SaveGameZoneContainerEntryData(3, 0, zone3),
            }), chapter: 1);
            session.CurrentZone = 3;
            return session;
        }

        // Hand-placed loot: residence containerType_scriptedLoot, drawn with the box row, no WLD placement.
        private static SaveGameContainerData Loot(int x, int y, int minChapter, int maxChapter) =>
            new SaveGameContainerData(
                new SaveGameContainerLocationData(zone: 3, minChapter: minChapter, maxChapter: maxChapter,
                    worldItemId: 162, x: x, y: y, actorNumber: 0),
                SaveGameContainerType.ScriptedLoot, numberOfItems: 0, capacity: 2,
                dataTypes: SaveGameContainerDataType.Lock,
                items: new SaveGameInventoryItemData[2],
                lockData: null, dialogData: null, shopData: null, encounterData: null,
                timestamp: null, globalStateIndex: null);

        /// <summary>
        /// The original's actor_spawnLocationActorsForChapter @0x5ab67 spawns a containerType_scriptedLoot record when the chapter is inside its band. That is
        /// the only thing that puts the DIE chest south of Yabon in the world (TASK-557): a plain
        /// chest is a WLD placement and not this pass's business, and a record banded to another
        /// chapter stays out.
        /// </summary>
        [Test]
        public void SelfSpawnedLoot_IsTheScriptedLootInsideItsChapterBand() {
            GameSession session = SessionWith(
                Loot(669600, 992800, minChapter: 0, maxChapter: 10),
                Loot(672800, 876000, minChapter: 2, maxChapter: 2),
                Chest(700000, 900000));

            List<RuntimeContainer> loot = session.SelfSpawnedLootInZone(3);

            Assert.AreEqual(1, loot.Count);
            Assert.AreEqual(669600, loot[0].X);
            Assert.AreEqual(992800, loot[0].Y);
            Assert.AreEqual(162, loot[0].WorldItemId);
            Assert.AreEqual(0, session.SelfSpawnedLootInZone(1).Count, "another zone's list is not this zone's");
        }

        /// <summary>Free pool records all park at zone 255 / (0,0). Indexing them by location would
        /// collapse them onto one key and lose every slot but the last, so they must stay out of it
        /// and remain reachable through the per-zone scan.</summary>
        [Test]
        public void FreePoolRecords_AreNotCollapsedIntoTheLocationIndex() {
            GameSession session = SessionWith(FreeSlot(), FreeSlot(), FreeSlot());

            Assert.IsNull(session.GetRuntimeContainerAt(255, 0, 0),
                "a parked pool slot is not a container standing at (255,0,0)");
            Assert.AreEqual(3, session.PoolRecordsInZone(3).Count,
                "all three slots must survive as claimable records");
        }

        [Test]
        public void ResolveGroundDropTarget_ClaimsAFreeSlotAndPlacesItAtThePartysFeet() {
            GameSession session = SessionWith(FreeSlot(), FreeSlot());
            session.GameTimeIn2Seconds = 4242;

            GroundDropTarget target = session.ResolveGroundDropTarget(3, 1000, 2000);

            Assert.IsTrue(target.Resolved);
            Assert.IsTrue(target.IsNewBag, "a claimed slot is a new bag, so the drop narrates it");
            Assert.IsFalse(target.Recycled);
            Assert.AreEqual(SaveGameContainerType.Bag, target.Container.ContainerType);
            Assert.AreEqual(3, target.Container.Zone);
            Assert.AreEqual(1000, target.Container.X);
            Assert.AreEqual(2000, target.Container.Y);
            Assert.AreEqual(4242, target.Container.Timestamp);
            Assert.IsTrue(target.Container.HeaderDirty, "the claim rewrote the record's identity");

            Assert.AreSame(target.Container, session.GetRuntimeContainerAt(3, 1000, 2000),
                "the claimed bag must be findable where it now stands — that is how the world "
                + "interaction path loots it");
        }

        // The record itself carries the dungeon bag: the original stamps 0x89 at the claim when the
        // zone is underground (actor_allocEncounterSlotEvictingLru @0x5aea4), so the save is right even if the bag is never drawn.
        [Test]
        public void ResolveGroundDropTarget_InAnUndergroundZone_ClaimsTheDungeonBag() {
            GameSession session = SessionWith(FreeSlot());
            session.CurrentZone = 3;
            session.CurrentZoneUnderground = true;

            GroundDropTarget target = session.ResolveGroundDropTarget(3, 1000, 2000);

            Assert.AreEqual(GroundContainerPool.UndergroundBagWorldItemId, target.Container.WorldItemId);
        }

        /// <summary>The engine's first pass (<c>GetContainerAtLocation</c>) finds a container already
        /// on the spot and simply transfers into it, leaving the pool untouched.</summary>
        [Test]
        public void ResolveGroundDropTarget_MergesIntoAContainerAlreadyOnThatSpot() {
            GameSession session = SessionWith(Chest(500, 600), FreeSlot());

            GroundDropTarget target = session.ResolveGroundDropTarget(3, 500, 600);

            Assert.IsTrue(target.Resolved);
            Assert.IsFalse(target.IsNewBag, "no spare bag is involved, so no bag line is played");
            Assert.AreEqual(SaveGameContainerType.Chest, target.Container.ContainerType);
            Assert.AreEqual(1, session.PoolRecordsInZone(3).FindAll(
                c => c.ContainerType == SaveGameContainerType.Free).Count);
        }

        [Test]
        public void ResolveGroundDropTarget_TwoDropsAtDifferentSpots_ClaimDistinctSlots() {
            GameSession session = SessionWith(FreeSlot(), FreeSlot());

            GroundDropTarget first = session.ResolveGroundDropTarget(3, 10, 20);
            GroundDropTarget second = session.ResolveGroundDropTarget(3, 30, 40);

            Assert.AreNotSame(first.Container, second.Container);
            Assert.AreSame(first.Container, session.GetRuntimeContainerAt(3, 10, 20));
            Assert.AreSame(second.Container, session.GetRuntimeContainerAt(3, 30, 40));
        }

        /// <summary>Dropping again where a bag already sits must reuse it rather than burn a second
        /// pool slot — the first pass finds it by exact position.</summary>
        [Test]
        public void ResolveGroundDropTarget_SecondDropOnTheSameSpot_ReusesTheBagAlreadyThere() {
            GameSession session = SessionWith(FreeSlot(), FreeSlot());

            GroundDropTarget first = session.ResolveGroundDropTarget(3, 10, 20);
            GroundDropTarget again = session.ResolveGroundDropTarget(3, 10, 20);

            Assert.AreSame(first.Container, again.Container);
            Assert.IsFalse(again.IsNewBag);
        }

        [Test]
        public void ResolveGroundDropTarget_PoolExhausted_RecyclesAndMovesTheBagsLocationKey() {
            GameSession session = SessionWith(FreeSlot());
            GroundDropTarget first = session.ResolveGroundDropTarget(3, 10, 20);
            Assert.IsTrue(first.Resolved);

            GroundDropTarget second = session.ResolveGroundDropTarget(3, 77, 88);

            Assert.IsTrue(second.Resolved);
            Assert.IsTrue(second.Recycled, "the only slot had to be reused");
            Assert.AreSame(first.Container, second.Container);
            Assert.IsNull(session.GetRuntimeContainerAt(3, 10, 20),
                "the recycled bag left its old spot; a stale key there would loot a pile that is "
                + "no longer standing");
            Assert.AreSame(second.Container, session.GetRuntimeContainerAt(3, 77, 88));
        }

        [Test]
        public void ResolveGroundDropTarget_ZoneWithNoPoolAtAll_IsUnresolvedSoTheDropIsRefused() {
            GameSession session = SessionWith(Chest(1, 2));

            GroundDropTarget target = session.ResolveGroundDropTarget(3, 900, 900);

            Assert.IsFalse(target.Resolved, "with nothing to claim the item must stay in the pack");
        }

        [Test]
        public void ReleaseGroundBagIfEmpty_FreesTheSlotAndUnindexesIt() {
            GameSession session = SessionWith(FreeSlot());
            GroundDropTarget target = session.ResolveGroundDropTarget(3, 10, 20);
            target.Container.Items.Add(new RuntimeItem(80, 1, 0));

            Assert.IsFalse(session.ReleaseGroundBagIfEmpty(target.Container),
                "a bag with loot in it stays on the ground");

            target.Container.Items.Clear();

            Assert.IsTrue(session.ReleaseGroundBagIfEmpty(target.Container));
            Assert.AreEqual(SaveGameContainerType.Free, target.Container.ContainerType);
            Assert.IsNull(session.GetRuntimeContainerAt(3, 10, 20));
            Assert.AreEqual(1, session.PoolRecordsInZone(3).FindAll(
                c => c.ContainerType == SaveGameContainerType.Free).Count,
                "the slot is back in the pool for the next drop");
        }

        [Test]
        public void GroundBagsInZone_ListsOnlyPlacedBags() {
            GameSession session = SessionWith(FreeSlot(), FreeSlot(), Chest(1, 2));
            Assert.IsEmpty(session.GroundBagsInZone(3));

            session.ResolveGroundDropTarget(3, 10, 20);

            List<RuntimeContainer> bags = session.GroundBagsInZone(3);
            Assert.AreEqual(1, bags.Count);
            Assert.AreEqual(10, bags[0].X);
        }

        /// <summary>
        /// A container record has exactly <c>capacity</c> item slots, and the next field (a shop's
        /// stock block, a lock) follows them. A count above capacity made the original read that
        /// field as items (TASK-1141), so the edit never carries more than the record holds.
        /// </summary>
        [Test]
        public void CollectDirtyContainerEdits_NeverWritesMoreItemsThanTheRecordHolds() {
            GameSession session = SessionWith(Chest(500, 600));
            RuntimeContainer chest = session.ResolveGroundDropTarget(3, 500, 600).Container;
            for (int i = 0; i < chest.Capacity + 2; i++) {
                chest.Items.Add(new RuntimeItem(80, 1, 0));
            }
            chest.Dirty = true;
            BakAgain.Tests.TestSupport.ExpectedLog.Expect(UnityEngine.LogType.Warning, "holds 8 items but has 6 slots");

            DirtyContainerEdit edit = session.CollectDirtyContainerEdits()[0];

            Assert.AreEqual(chest.Capacity, edit.NumberOfItems);
            Assert.AreEqual(chest.Capacity * 4, edit.LiveItemBytes.Length);
        }

        /// <summary>A claimed bag has to reach the save writer with its rewritten header, or the
        /// pile would be gone on reload while the pool slot stayed consumed.</summary>
        [Test]
        public void CollectDirtyContainerEdits_CarriesTheClaimedHeaderAndTimestamp() {
            GameSession session = SessionWith(FreeSlot());
            session.GameTimeIn2Seconds = 1234;
            GroundDropTarget target = session.ResolveGroundDropTarget(3, 0x1122, 0x3344);
            target.Container.Items.Add(new RuntimeItem(80, 1, 0));

            IReadOnlyList<DirtyContainerEdit> edits = session.CollectDirtyContainerEdits();

            Assert.AreEqual(1, edits.Count);
            DirtyContainerEdit edit = edits[0];
            Assert.NotNull(edit.HeaderBytes, "the claim changed the record's identity, not just items");
            Assert.AreEqual(3, edit.HeaderBytes[0]);                                  // zone
            Assert.AreEqual(0x0A, edit.HeaderBytes[1]);                               // chapters 0..10
            Assert.AreEqual((byte)SaveGameContainerType.Bag, edit.HeaderBytes[12]);
            Assert.AreEqual(20, edit.HeaderBytes[14], "capacity must not move — the record's size "
                + "is what keeps the save patch exact");
            Assert.AreEqual(1, edit.NumberOfItems);
            Assert.GreaterOrEqual(edit.TimestampOffset, 0);
            Assert.AreEqual(1234, edit.Timestamp);
        }

        /// <summary>
        /// The recycler destroys the least-recently-TOUCHED bag, so touching has to mean "last
        /// used", not "created" — otherwise a pile the player keeps returning to is the first one
        /// thrown away. Every content change marks the record dirty, and that is the moment the
        /// stamp moves.
        /// </summary>
        [Test]
        public void AGroundBagIsRestampedWheneverItsContentsChange() {
            GameSession session = SessionWith(FreeSlot());
            session.GameTimeIn2Seconds = 1000;
            GroundDropTarget target = session.ResolveGroundDropTarget(3, 1000, 2000);
            Assert.AreEqual(1000, target.Container.Timestamp, "claimed at 1000");

            // Hours later the player comes back and takes something out of the pile.
            session.GameTimeIn2Seconds = 5000;
            target.Container.Items.Add(new RuntimeItem(80, 1, 0));
            target.Container.Dirty = true;

            Assert.AreEqual(5000, target.Container.Timestamp,
                "the pile was last used at 5000, and that is what the recycler must order by");
        }

        [Test]
        public void TheOlderPileIsTheOneRecycled_EvenIfItWasClaimedSecond() {
            GameSession session = SessionWith(FreeSlot(), FreeSlot());
            session.GameTimeIn2Seconds = 100;
            GroundDropTarget first = session.ResolveGroundDropTarget(3, 10, 20);
            session.GameTimeIn2Seconds = 200;
            GroundDropTarget second = session.ResolveGroundDropTarget(3, 30, 40);

            // The player keeps using the FIRST pile, so the second is now the stale one.
            session.GameTimeIn2Seconds = 900;
            first.Container.Items.Add(new RuntimeItem(80, 1, 0));
            first.Container.Dirty = true;

            session.GameTimeIn2Seconds = 1000;
            GroundDropTarget third = session.ResolveGroundDropTarget(3, 50, 60);

            Assert.IsTrue(third.Recycled);
            Assert.AreSame(second.Container, third.Container,
                "the pile nobody has touched since it was made is the one to go");
        }

        /// <summary>A plain chest has no timestamp sub-record, so nothing to stamp and no header
        /// write — looting one must stay an item-only edit.</summary>
        [Test]
        public void AContainerWithNoTimestampSubRecordIsUnaffected() {
            GameSession session = SessionWith(Chest(500, 600));
            RuntimeContainer chest = session.GetRuntimeContainerAt(3, 500, 600);
            session.GameTimeIn2Seconds = 7777;

            chest.Items.Add(new RuntimeItem(80, 1, 0));
            chest.Dirty = true;

            Assert.IsNull(chest.Timestamp);
            Assert.IsFalse(chest.HeaderDirty);
        }

        /// <summary>
        /// A spent trap goes down with the record: the original zeroes the trap damage in the save
        /// (handle_Container 0x773e9 / 0x77638), so the chest does not explode again after a
        /// reload. The port kept it in a session flag (TASK-1102).
        /// </summary>
        [Test]
        public void CollectDirtyContainerEdits_CarriesASpentTrap() {
            var trapped = new SaveGameContainerData(
                new SaveGameContainerLocationData(zone: 3, minChapter: 1, maxChapter: 9,
                    worldItemId: 195, x: 700, y: 800, actorNumber: 0),
                SaveGameContainerType.Chest, numberOfItems: 0, capacity: 4,
                dataTypes: SaveGameContainerDataType.Lock,
                items: new SaveGameInventoryItemData[4],
                lockData: new SaveGameContainerLockData(0, 50, 0, 40), dialogData: null,
                shopData: null, encounterData: null, timestamp: null, globalStateIndex: null);
            GameSession session = SessionWith(trapped);
            RuntimeContainer chest = session.GetRuntimeContainerAt(3, 700, 800);

            chest.SpendTrap();

            IReadOnlyList<DirtyContainerEdit> edits = session.CollectDirtyContainerEdits();
            Assert.AreEqual(1, edits.Count);
            Assert.AreEqual(16 + 4 * 4, edits[0].LockOffset, "the lock sub-record follows the items");
            CollectionAssert.AreEqual(new byte[] { 0, 50, 0, 0 }, edits[0].LockBytes,
                "only the trap damage is zeroed");
        }

        /// <summary>Looting must not start writing headers: that path is unchanged and its edits
        /// stay item-only.</summary>
        /// <summary>A party pack is written on every save, changed or not, as the original's
        /// saveMenu_flushPartyToTemp does; an untouched chest still is not (TASK-1224).</summary>
        [Test]
        public void CollectDirtyContainerEdits_AlwaysWritesAPartyPack() {
            var slots = new SaveGameInventoryItemData[24];
            slots[0] = new SaveGameInventoryItemData(60, 3, 0);
            var pack = new SaveGameContainerData(
                new SaveGameContainerLocationData(zone: 0, minChapter: 0, maxChapter: 9,
                    worldItemId: 0, x: 0, y: 0, actorNumber: 1),
                SaveGameContainerType.Inventory, 1, 24, 0, slots,
                null, null, null, null, null, null);
            var session = new GameSession();
            session.SetZoneContainersForTest(new SaveGameZoneContainerStateData(new[] {
                new SaveGameZoneContainerEntryData(0, 0, new[] { pack }),
                new SaveGameZoneContainerEntryData(3, 0, new[] { Chest(500, 600) }),
            }), chapter: 1);
            session.GetActorInventory(0).Items[0] = new RuntimeItem(60, 2, 0);   // a charge spent, not marked

            IReadOnlyList<DirtyContainerEdit> edits = session.CollectDirtyContainerEdits();

            Assert.AreEqual(1, edits.Count, "the pack, and not the untouched chest");
            Assert.AreEqual(2, edits[0].LiveItemBytes[1], "with the spent charge");
        }

        [Test]
        public void CollectDirtyContainerEdits_PlainLootingStillPatchesItemsOnly() {
            GameSession session = SessionWith(Chest(500, 600));
            RuntimeContainer chest = session.GetRuntimeContainerAt(3, 500, 600);
            chest.Items.Add(new RuntimeItem(80, 1, 0));
            chest.Dirty = true;

            IReadOnlyList<DirtyContainerEdit> edits = session.CollectDirtyContainerEdits();

            Assert.AreEqual(1, edits.Count);
            Assert.IsNull(edits[0].HeaderBytes);
            Assert.AreEqual(-1, edits[0].TimestampOffset);
        }

        private static RuntimeContainer PileOf(int count) {
            var pile = new RuntimeContainer();
            for (var i = 0; i < count; i++) {
                pile.Items.Add(new RuntimeItem((byte)(10 + i % 50), 1, 0));
            }
            return pile;
        }

        /// <summary>
        /// The original overflows the bag it moves the pile into (itemUse_openGroundPile @0x59a7f copies with no
        /// capacity check), and the save then keeps only what fits. The port's call (owner,
        /// 2026-11-30): fill a second bag on the same spot (TASK-1155 #1).
        /// </summary>
        [Test]
        public void StowGroundPile_MoreThanABagHolds_FillsASecondBagOnTheSameSpot() {
            GameSession session = SessionWith(FreeSlot(), FreeSlot());
            RuntimeContainer pile = PileOf(25);

            List<RuntimeContainer> bags = session.StowGroundPile(pile, 3, 1000, 2000);

            Assert.AreEqual(2, bags.Count);
            Assert.AreEqual(20, bags[0].Items.Count, "the first bag is filled to its capacity");
            Assert.AreEqual(5, bags[1].Items.Count, "and the rest goes in the second");
            Assert.AreNotSame(bags[0], bags[1]);
            Assert.AreNotEqual((1000, 2000), (bags[1].X, bags[1].Y), "on a spot of its own, beside the first");
            Assert.AreEqual(0, pile.Items.Count);
        }

        [Test]
        public void StowGroundPile_NeverRecyclesAnotherPileForTheOverflow() {
            // One free slot and one bag already holding a pile elsewhere: the overflow must not
            // empty that bag (a claim does). The rest stays in the first bag (release review 0.8.4).
            GameSession session = SessionWith(FreeSlot(), FreeSlot());
            RuntimeContainer other = session.StowGroundPile(PileOf(3), 3, 5000, 5000)[0];

            List<RuntimeContainer> bags = session.StowGroundPile(PileOf(25), 3, 1000, 2000);

            Assert.AreEqual(3, other.Items.Count, "the older pile is untouched");
            Assert.AreEqual(1, bags.Count);
            Assert.AreEqual(25, bags[0].Items.Count);
        }

        [Test]
        public void StowGroundPile_TheOverflowBagHasASpotOfItsOwn_AndAFullOneIsNotReturned() {
            // A full container already on the spot takes nothing. A world click opens the FIRST
            // container on a spot, so an extra bag sharing it could never be reached.
            GameSession session = SessionWith(FreeSlot(), FreeSlot());
            RuntimeContainer full = session.StowGroundPile(PileOf(20), 3, 1000, 2000)[0];
            Assert.AreEqual(20, full.Items.Count, "control: the spot's bag is full");

            List<RuntimeContainer> bags = session.StowGroundPile(PileOf(5), 3, 1000, 2000);

            Assert.AreEqual(1, bags.Count, "only a bag that took items is returned");
            Assert.AreEqual(5, bags[0].Items.Count);
            Assert.AreNotEqual((1000, 2000), (bags[0].X, bags[0].Y), "on a spot of its own");
            Assert.AreSame(bags[0], session.GetRuntimeContainerAt(3, bags[0].X, bags[0].Y),
                "and the first container there, so a click reaches it");
        }

        [Test]
        public void StowGroundPile_NoOtherBagToHave_KeepsEverythingInTheFirst() {
            // One pool record: claiming "another" would recycle the bag just filled and drop it.
            GameSession session = SessionWith(FreeSlot());
            RuntimeContainer pile = PileOf(25);

            List<RuntimeContainer> bags = session.StowGroundPile(pile, 3, 1000, 2000);

            Assert.AreEqual(1, bags.Count);
            Assert.AreEqual(25, bags[0].Items.Count, "nothing is dropped; it overflows as the original's does");
            Assert.AreEqual(0, pile.Items.Count);
        }
    }
}
