namespace BakAgain.Tests.PlayMode.World {
    using System.Collections.Generic;
    using BakAgain.Core;
    using BakAgain.Core.Services;
    using BakAgain.Tests.Editor.World;
    using BakAgain.Tests.PlayMode.UI.Inventory;
    using BakAgain.World;
    using BakAgain.World.Collision;
    using BakAgain.World.Hotspots;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Config;
    using GameData.Resources.Data;
    using GameData.Resources.World;
    using NUnit.Framework;

    /// <summary>
    /// A step the activate pass turns back is put back BEFORE anything it queued runs: the original's
    /// pass only marks events pending, the original's MoveParty_impl @0x71902 restores the position, and the fight, trap or
    /// speech runs from the main loop afterwards (MainGameLoop @0x6c1da). The port ran them on the forward
    /// cell and rolled back after (TASK-1218). Drives the real PartyMovement, activator, dispatcher
    /// and HotspotService.
    /// </summary>
    public class TurnedBackStepDispatchOrderTests {
        private const int Cell = RoadTravel.CellSize;
        private const short East = unchecked((short)0xC000);
        private static int C(int cell) => (cell * Cell) + RoadTravel.HalfCell;

        private sealed class WhereSpoken : NoOpDialogs {
            public GameSession Session;
            public readonly List<(int X, int Y)> At = new();

            public override UniTask<int> ShowById(int id, System.Threading.CancellationToken ct = default) {
                At.Add((Session.PositionX, Session.PositionY));
                return UniTask.FromResult(0);
            }
        }

        /// <summary>D4: a step east onto the next chunk, turned back by a block on its first cell. The
        /// original resyncs after the restore (MoveParty_impl @0x71902); the port left the new chunk current with
        /// none of its actors placed, and the next step wrote them all Removed.</summary>
        [Test]
        public void ACrossingTurnedBack_LeavesTheOldChunkCurrentAndRedrawsIt() {
            var session = new GameSession { PositionX = C(39), PositionY = C(20), Rotation = East };
            var clock = new GameClock(session);
            var records = new List<ProximityRecord> {
                new(TownGateStepTests.Entry(0, 32000), 32000, 32000, 0, 0),
                new(TownGateStepTests.Entry(0, 32000), 96000, 32000, 0, 0),
            };
            for (int x = 37; x <= 42; x++) {
                records.Add(new ProximityRecord(TownGateStepTests.Entry(1, 700), C(x), C(20), 0, 0));
            }
            var prefs = new FakePreferencesService();
            prefs.Current.StepSize = StepSize.Large;
            PartyMovement movement = null;
            var hotspots = new HotspotService(null, null, session, new NoOpDialogs(), movementAccessor: () => movement);
            movement = new PartyMovement(session,
                new MovementData("MOVEMENT.DAT") {
                    StepDistances = new[] { 400, 800, 1600 },
                    TurnAngles = new[] { 0x1000, 0x2000, 0x4000 },
                    SecondsPerStep = new[] { 60, 120, 240 },
                },
                prefs, camera: null, cameraHeightZ: 0, cameraPitch: 0,
                collision: new ProximityWorld(records, TownGateStepTests.AlwaysDraw()),
                hotspotPass: hotspots.ActivateAtPartyPosition, clock: clock);
            hotspots.SetZoneForTest(1,
                byChunk: new Dictionary<(int x, int y), List<TileEventTrigger>> {
                    [(0, 0)] = new List<TileEventTrigger>(),
                    [(1, 0)] = new List<TileEventTrigger> {
                        new TileEventTrigger { Type = TileEventType.Bloc, EntryNumber = 0, StartX = 0, EndX = 0, StartY = 20, EndY = 20, Repeatable = 1 },
                    },
                });
            hotspots.ActivateAtPartyPosition(session.PositionX, session.PositionY);   // the party is on chunk (0,0)
            Assert.IsFalse(hotspots.TakeChunkRedrawOwed(), "control: nothing owed before the step");

            movement.MoveForward();

            Assert.AreEqual((C(39), C(20)), (session.PositionX, session.PositionY), "the block turned the step back");
            Assert.IsTrue(hotspots.TakeChunkRedrawOwed(), "the chunk the party is back on is placed again");
            Assert.IsFalse(hotspots.ResyncEncounterChunk(),
                "and it is current again, so the chunk never entered is not left (its actors not written off)");
        }

        [Test]
        public void ASpeechQueuedOnATurnedBackStep_IsSpokenFromWhereThePartyStood() {
            var session = new GameSession { PositionX = C(13), PositionY = C(20), Rotation = East };
            var clock = new GameClock(session);
            var dialogs = new WhereSpoken { Session = session };
            var records = new List<ProximityRecord> { new(TownGateStepTests.Entry(0, 32000), 32000, 32000, 0, 0) };
            for (int x = 12; x <= 16; x++) {
                records.Add(new ProximityRecord(TownGateStepTests.Entry(1, 700), C(x), C(20), 0, 0));
            }
            var prefs = new FakePreferencesService();
            prefs.Current.StepSize = StepSize.Large;
            PartyMovement movement = null;
            var hotspots = new HotspotService(null, null, session, dialogs, movementAccessor: () => movement);
            movement = new PartyMovement(session,
                new MovementData("MOVEMENT.DAT") {
                    StepDistances = new[] { 400, 800, 1600 },
                    TurnAngles = new[] { 0x1000, 0x2000, 0x4000 },
                    SecondsPerStep = new[] { 60, 120, 240 },
                },
                prefs, camera: null, cameraHeightZ: 0, cameraPitch: 0,
                collision: new ProximityWorld(records, TownGateStepTests.AlwaysDraw()),
                hotspotPass: hotspots.ActivateAtPartyPosition, clock: clock);
            hotspots.SetZoneForTest(1,
                byChunk: new Dictionary<(int x, int y), List<TileEventTrigger>> {
                    [(0, 0)] = new List<TileEventTrigger> {
                        // A block that turns the step back, and a speech queued on the same cell.
                        new TileEventTrigger { Type = TileEventType.Bloc, EntryNumber = 0, StartX = 14, EndX = 14, StartY = 20, EndY = 20, Repeatable = 1 },
                        new TileEventTrigger { Type = TileEventType.Dial, EntryNumber = 0, StartX = 14, EndX = 14, StartY = 20, EndY = 20, Repeatable = 1 },
                    },
                },
                dial: new DefFamilyFile<DefDialEntry>("DEF_DIAL.DAT", new List<DefRecord<DefDialEntry>> {
                    new DefRecord<DefDialEntry> { Status = 1, Payload = new DefDialEntry { DialogId = 77 } },
                }));
            long before = clock.Ticks;

            movement.MoveForward();

            CollectionAssert.AreEqual(new[] { (C(13), C(20)) }, dialogs.At,
                "spoken once, from the cell the party stepped from");
            Assert.AreEqual((C(13), C(20)), (session.PositionX, session.PositionY), "the step stays turned back");
            Assert.AreEqual(before + TownGateStepTests.TicksPerLargeStep, clock.Ticks, "and is charged once");
        }
    }
}
