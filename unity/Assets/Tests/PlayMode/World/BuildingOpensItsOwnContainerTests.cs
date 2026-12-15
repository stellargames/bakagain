namespace BakAgain.Tests.PlayMode.World {
    using BakAgain.Tests.TestSupport;
    using System.Collections;
    using BakAgain.Core;
    using BakAgain.UI.Inventory;
    using BakAgain.World;
    using BakAgain.World.Converters;
    using BakAgain.World.Interaction;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Data;
    using GameData.Resources.Inventory;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;
    using Stubs = BakAgain.Tests.PlayMode.UI.Inventory;

    /// <summary>
    /// A building whose message opens the inventory opens it on the building's OWN container.
    /// </summary>
    /// <remarks>
    /// The original's handle_Building @0x76b39 — <c>inventoryScreen_run(actor, 0, 0)</c>, with <c>actor</c>
    /// the clicked object's record. Tyr-Sog's inn is the case in hand: Geoffrey's "What would you
    /// like?" opened a member's pack because the screen was pushed unbound, and no food could be
    /// bought (TASK-555). The menu starts on a member's pack here for exactly that reason.
    /// </remarks>
    public class BuildingOpensItsOwnContainerTests {
        private const int InnX = 996023;
        private const int InnY = 1133591;

        private sealed class RecordingNavigator : BakAgain.UI.Navigation.IScreenNavigator {
            public BakAgain.UI.Navigation.IScreen Pushed;
            public BakAgain.UI.Navigation.IScreen Current => Pushed;
            public UniTask ResetTo(BakAgain.UI.Navigation.IScreen root) => UniTask.CompletedTask;
            public UniTask Push(BakAgain.UI.Navigation.IScreen screen) {
                Pushed = screen;
                return UniTask.CompletedTask;
            }
            public UniTask PushAndWaitAsync(BakAgain.UI.Navigation.IScreen screen) => Push(screen);
            public UniTask Pop() => UniTask.CompletedTask;
            public UniTask Replace(BakAgain.UI.Navigation.IScreen screen) => UniTask.CompletedTask;
            public UniTask Clear() => UniTask.CompletedTask;
        }

        private static SaveGameContainerData Inn(int openEvent = 0) {
            var items = new SaveGameInventoryItemData[6];
            items[0] = new SaveGameInventoryItemData(72, 7, 0); // Rations x7
            return new SaveGameContainerData(
                new SaveGameContainerLocationData(zone: 1, minChapter: 0, maxChapter: 10,
                    worldItemId: 0, x: InnX, y: InnY, actorNumber: 0),
                SaveGameContainerType.FixedWorldItem, numberOfItems: 1, capacity: 6,
                dataTypes: SaveGameContainerDataType.Dialog | SaveGameContainerDataType.Shop
                    | SaveGameContainerDataType.Timestamp,
                items: items,
                lockData: null,
                dialogData: new SaveGameContainerDialogData(examineMessageIndex: 3,
                    flags: (byte)GameData.Resources.World.FixedObjectClick.OpensInventoryFlag,
                    dialogId: 3100287),
                shopData: new SaveGameContainerShopData(0, 10, 0, 10, 40, 30, 0, 0, 0, 0, 0, 0, 0, 0,
                    GameData
.ShopItemCategories.Miscellaneous),
                encounterData: openEvent == 0 ? null : new SaveGameContainerEncounterData(0, openEvent, 0, 0, 0, 0, 0),
                timestamp: 0, globalStateIndex: null);
        }

        [UnityTest]
        public IEnumerator AFlagTwoBuildingOpensTheInventoryOnItsOwnShop() => UniTask.ToCoroutine(async () => {
            var session = new GameSession();
            session.SetZoneContainersForTest(new SaveGameZoneContainerStateData(new[] {
                new SaveGameZoneContainerEntryData(1, 0, new[] { Inn() }),
            }), chapter: 1);
            session.CurrentZone = 1;

            var menuGo = new GameObject("InventoryMenuUnderTest");
            var panelSettings = BakAgain.Tests.TestSupport.TestPanelSettings.Create();
            var entity = new GameObject("inn").AddComponent<WorldEntity>();
            try {
                menuGo.AddComponent<UIDocument>().panelSettings = panelSettings;
                var menu = menuGo.AddComponent<InventoryMenu>();
                menu.Construct(session, new Stubs.NoOpResources(), new Stubs.NoOpNavigator(),
                    new BakAgain.Core.Services.DialogExecutor(
                        new Microsoft.Extensions.Logging.Abstractions.NullLogger<
                            BakAgain.Core.Services.DialogExecutor>(),
                        session, new BakAgain.Core.Services.GameClock(session)),
                    new Stubs.NoOpDialogs());

                entity.Behavior = "building";
                entity.EntityType = GameData.Resources.World.WorldEntityType.Building;
                entity.Interaction = new InteractionProfile();
                entity.transform.position = BakCoordinateConverter.ConvertPosition(InnX, InnY, 0);

                var navigator = new RecordingNavigator();
                var handler = new BuildingInteractionHandler(session, new Stubs.NoOpDialogs(), menu,
                    navigator);

                await handler.HandleAsync(entity, isPrimary: true);

                Assert.AreSame(menu, navigator.Pushed, "the click opens the inventory");
                var bound = (RuntimeContainer)typeof(InventoryMenu)
                    .GetField("_container", System.Reflection.BindingFlags.NonPublic
                        | System.Reflection.BindingFlags.Instance)
                    .GetValue(menu);
                Assert.IsNotNull(bound, "the screen is bound to a container, not a member's pack");
                Assert.AreSame(session.GetLiveContainerAt(1, InnX, InnY), bound,
                    "the container is the clicked building's own record");
                Assert.IsTrue(bound.IsShop, "a container with a shop subrecord opens as its shop");
            } finally {
                Object.DestroyImmediate(entity.gameObject);
                Object.DestroyImmediate(menuGo);
                Object.DestroyImmediate(panelSettings);
            }
        });

        /// <summary>
        /// Opening a building's shelf writes its open event, as every inventory screen does on a
        /// container with a hotspot subrecord (inventoryScreen_run @0x546f3). The port wrote it only from the
        /// chest path, so the zone-3 house1 shelf never set 7993, which DIAL_Z19 and DIAL_Z30 read
        /// (TASK-1216).
        /// </summary>
        [UnityTest]
        public IEnumerator OpeningABuildingsShelf_WritesItsOpenEvent() => UniTask.ToCoroutine(async () => {
            const int openEvent = 7993;
            var session = new GameSession();
            session.SetZoneContainersForTest(new SaveGameZoneContainerStateData(new[] {
                new SaveGameZoneContainerEntryData(1, 0, new[] { Inn(openEvent) }),
            }), chapter: 1);
            session.CurrentZone = 1;
            var menuGo = new GameObject("InventoryMenuUnderTest");
            var panelSettings = BakAgain.Tests.TestSupport.TestPanelSettings.Create();
            var entity = new GameObject("house").AddComponent<WorldEntity>();
            try {
                menuGo.AddComponent<UIDocument>().panelSettings = panelSettings;
                var menu = menuGo.AddComponent<InventoryMenu>();
                menu.Construct(session, new Stubs.NoOpResources(), new Stubs.NoOpNavigator(),
                    new BakAgain.Core.Services.DialogExecutor(
                        new Microsoft.Extensions.Logging.Abstractions.NullLogger<
                            BakAgain.Core.Services.DialogExecutor>(),
                        session, new BakAgain.Core.Services.GameClock(session)),
                    new Stubs.NoOpDialogs());
                entity.Behavior = "building";
                entity.EntityType = GameData.Resources.World.WorldEntityType.Building;
                entity.Interaction = new InteractionProfile();
                entity.transform.position = BakCoordinateConverter.ConvertPosition(InnX, InnY, 0);
                Assert.AreNotEqual(1, session.GetGlobalValue(openEvent) ?? 0, "clear before the open");

                await new BuildingInteractionHandler(session, new Stubs.NoOpDialogs(), menu, new RecordingNavigator())
                    .HandleAsync(entity, isPrimary: true);

                Assert.AreEqual(1, session.GetGlobalValue(openEvent), "the open event is written");
            } finally {
                Object.DestroyImmediate(entity.gameObject);
                Object.DestroyImmediate(menuGo);
                Object.DestroyImmediate(panelSettings);
            }
        });

        /// <summary>
        /// A right-click describes the building by its examine index, handed to dialog 0x60 in
        /// global_30000_evtArgCount (handle_Building @0x76b39) - Var 0, global 30000, which is what 0x60's arms test.
        /// The port wrote 30011, so every building was described by arm 0, "Private residence"
        /// (TASK-1123: the Crossroads Shop).
        /// </summary>
        [UnityTest]
        public IEnumerator ADescribeHandsTheExamineIndexToVarZero() => UniTask.ToCoroutine(async () => {
            var session = new GameSession();
            session.SetZoneContainersForTest(new SaveGameZoneContainerStateData(new[] {
                new SaveGameZoneContainerEntryData(1, 0, new[] { Inn() }),
            }), chapter: 1);
            session.CurrentZone = 1;
            session.PositionX = InnX;
            session.PositionY = InnY;
            var entity = new GameObject("inn").AddComponent<WorldEntity>();
            try {
                entity.Behavior = "building";
                entity.EntityType = GameData.Resources.World.WorldEntityType.Building;
                entity.Interaction = new InteractionProfile();
                entity.transform.position = BakCoordinateConverter.ConvertPosition(InnX, InnY, 0);
                var dialogs = new RecordingDialogs();
                int? argAtShow = null;
                dialogs.OnShow = () => argAtShow = session.GetGlobalValue(30000);
                var handler = new BuildingInteractionHandler(session, dialogs, null, new RecordingNavigator());

                await handler.HandleAsync(entity, isPrimary: false);

                CollectionAssert.Contains(dialogs.Shown, GameData.Resources.World.FixedObjectClick.DescribeDialog);
                Assert.AreEqual(3, argAtShow, "the Inn's examine index, in Var 0");
            } finally {
                Object.DestroyImmediate(entity.gameObject);
            }
        });

        /// <summary>
        /// A locked building runs its lock before anything else: Stellan's house in Eggley (zone 2,
        /// lock 103, Nivek's key only) must not open for a party without the key. The original's handle_Building @0x76b39 —
        /// <c>if (lookupkey != 0) { if (picklock_openScreenWithBestPicker(lookupkey, 2, 0) == 0) goto cleanup;</c>.
        /// The port skipped the lock, so the house opened in any chapter and the spy note could be
        /// taken and lost long before chapter 6 needs it (forum p169).
        /// </summary>
        [UnityTest]
        public IEnumerator ALockedBuildingWithoutItsKey_StaysShut() => UniTask.ToCoroutine(async () => {
            const int houseX = 1316994, houseY = 996690;
            var items = new SaveGameInventoryItemData[1];
            items[0] = new SaveGameInventoryItemData(120, 8, 0);   // the spy note
            var house = new SaveGameContainerData(
                new SaveGameContainerLocationData(zone: 2, minChapter: 0, maxChapter: 10,
                    worldItemId: 122, x: houseX, y: houseY, actorNumber: 6274),
                SaveGameContainerType.FixedWorldItem, numberOfItems: 1, capacity: 1,
                dataTypes: SaveGameContainerDataType.Lock | SaveGameContainerDataType.Dialog,
                items: items,
                lockData: new SaveGameContainerLockData(0, 103, 0, 0),
                dialogData: new SaveGameContainerDialogData(examineMessageIndex: 2,
                    flags: (byte)GameData.Resources.World.FixedObjectClick.OpensInventoryFlag,
                    dialogId: 3100265),
                shopData: null, encounterData: null, timestamp: null, globalStateIndex: null);
            var session = new GameSession();
            session.SetZoneContainersForTest(new SaveGameZoneContainerStateData(new[] {
                new SaveGameZoneContainerEntryData(2, 0, new[] { house }),
            }), chapter: 2);
            session.CurrentZone = 2;
            var menuGo = new GameObject("InventoryMenuUnderTest");
            var panelSettings = BakAgain.Tests.TestSupport.TestPanelSettings.Create();
            var entity = new GameObject("stellan").AddComponent<WorldEntity>();
            try {
                menuGo.AddComponent<UIDocument>().panelSettings = panelSettings;
                var menu = menuGo.AddComponent<InventoryMenu>();
                menu.Construct(session, new Stubs.NoOpResources(), new Stubs.NoOpNavigator(),
                    new BakAgain.Core.Services.DialogExecutor(
                        new Microsoft.Extensions.Logging.Abstractions.NullLogger<
                            BakAgain.Core.Services.DialogExecutor>(),
                        session, new BakAgain.Core.Services.GameClock(session)),
                    new Stubs.NoOpDialogs());
                entity.Behavior = "building";
                entity.EntityType = GameData.Resources.World.WorldEntityType.Building;
                entity.Interaction = new InteractionProfile();
                entity.transform.position = BakCoordinateConverter.ConvertPosition(houseX, houseY, 0);
                var dialogs = new RecordingDialogs();
                var navigator = new RecordingNavigator();

                await new BuildingInteractionHandler(session, dialogs, menu, navigator)
                    .HandleAsync(entity, isPrimary: true);

                Assert.IsNull(navigator.Pushed, "no screen opens: no key, no picks");
                CollectionAssert.DoesNotContain(dialogs.Shown, 3100265, "not \"Thankful his key had worked\"");
                Assert.AreEqual(1, session.GetLiveContainerAt(2, houseX, houseY).Items.Count, "the note stays");
            } finally {
                Object.DestroyImmediate(entity.gameObject);
                Object.DestroyImmediate(menuGo);
                Object.DestroyImmediate(panelSettings);
            }
        });

        private const int DwellingX = 991176;
        private const int DwellingY = 677660;
        private const int DwellingMessage = 3100267;   // "...assured that they were alone, went inside"

        private sealed class RecordingDialogs : Stubs.NoOpDialogs {
            public readonly System.Collections.Generic.List<int> Shown = new();
            public System.Action OnShow;
            public override UniTask<int> ShowById(int id, System.Threading.CancellationToken ct = default) {
                OnShow?.Invoke();
                Shown.Add(id);
                return UniTask.FromResult(0);
            }
        }

        private static SaveGameContainerData Dwelling() =>
            new SaveGameContainerData(
                new SaveGameContainerLocationData(zone: 9, minChapter: 0, maxChapter: 10,
                    worldItemId: 125, x: DwellingX, y: DwellingY, actorNumber: 0),
                SaveGameContainerType.FixedWorldItem, numberOfItems: 0, capacity: 6,
                dataTypes: SaveGameContainerDataType.Dialog | SaveGameContainerDataType.Encounter,
                items: System.Array.Empty<SaveGameInventoryItemData>(),
                lockData: null,
                dialogData: new SaveGameContainerDialogData(examineMessageIndex: 0,
                    flags: (byte)GameData.Resources.World.FixedObjectClick.OpensInventoryFlag,
                    dialogId: DwellingMessage),
                shopData: null,
                encounterData: new SaveGameContainerEncounterData(0, 0, 0, 0, 1, 19, 24),
                timestamp: null, globalStateIndex: null);

        // The original's handle_Building @0x76b39: a building's message plays AFTER its hotspot dispatch (no shipped record
        // sets MessageFirstFlag), and a dispatch that springs an ambush ends the click before it.
        // The Crystal Grove's Cup dwelling said "finally assured that they were alone" and then
        // attacked; the original opens straight on the ambush's "The door burst open".
        [UnityTest]
        public IEnumerator AnAmbushSpringsBeforeTheBuildingSpeaks() => UniTask.ToCoroutine(async () => {
            foreach (var (trap, speaks) in new[] {
                         (BakAgain.World.Hotspots.HotspotService.TrapDispatch.Blocks, false),
                         (BakAgain.World.Hotspots.HotspotService.TrapDispatch.Proceed, true) }) {
                var session = new GameSession();
                session.SetZoneContainersForTest(new SaveGameZoneContainerStateData(new[] {
                    new SaveGameZoneContainerEntryData(9, 0, new[] { Dwelling() }),
                }), chapter: 8);
                session.CurrentZone = 9;
                session.PositionX = DwellingX;
                session.PositionY = DwellingY + 1200;
                var entity = new GameObject("dwelling").AddComponent<WorldEntity>();
                try {
                    entity.Behavior = "building";
                    entity.EntityType = GameData.Resources.World.WorldEntityType.Building;
                    entity.Interaction = new InteractionProfile();
                    entity.transform.position = BakCoordinateConverter.ConvertPosition(DwellingX, DwellingY, 0);
                    var dialogs = new RecordingDialogs();
                    var handler = new BuildingInteractionHandler(session, dialogs, null,
                        new RecordingNavigator(), fireTrap: (x, y) => trap);

                    await handler.HandleAsync(entity, isPrimary: true);

                    Assert.AreEqual(speaks, dialogs.Shown.Contains(DwellingMessage),
                        trap + ": the message plays only when the hotspot lets the click go on");
                } finally {
                    Object.DestroyImmediate(entity.gameObject);
                }
            }
        });
    }
}
