namespace BakAgain.Tests.PlayMode.UI.Inventory {
    using System.Collections.Generic;
    using System.Reflection;
    using BakAgain.Core;
    using BakAgain.UI.Inventory;
    using GameData;
    using GameData.Resources.Data;
    using GameData.Resources.Inventory;
    using GameData.Resources.Object;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// An item that its own use spends still makes its use sound (forum p=50: the scroll, the Herbal
    /// Pack, the last Aventurine). The original plays <c>soundId_nrOfTimes</c> from the record it already holds
    /// and only then removes the item (Use_Item @0x58cbd); the port looked the sound up in the slot
    /// after the use, where the next item had moved up.
    /// </summary>
    public class ItemUseCueTests {
        private const int LightBowstringId = 77, LightCrossbowId = 30, BowstringCue = 22;
        private const int ShopCue = 0x3c; // BUY: the shop's item flight, the original's invUi_animateItemFlight @0x56e7f

        private readonly List<int> _cues = new();
        private GameObject _go;
        private PanelSettings _panelSettings;

        [SetUp]
        public void SetUp() {
            _cues.Clear();
            BakAgain.Audio.MenuSoundService.CueRequested += _cues.Add;
        }

        [TearDown]
        public void TearDown() {
            BakAgain.Audio.MenuSoundService.CueRequested -= _cues.Add;
            if (_go != null) { Object.DestroyImmediate(_go); }
            if (_panelSettings != null) { Object.DestroyImmediate(_panelSettings); }
        }

        /// <summary>
        /// A purchase sounds (forum p=50, "no coin noises"). The original's buy is the ordinary drop
        /// on a portrait, whose item flight plays BUY when the other side is a shop (invUi_animateItemFlight @0x56e7f).
        /// </summary>
        [Test]
        public void ABuyPlaysTheShopSound() {
            InventoryMenu menu = Build(out GameSession session, out RuntimeContainer pack);
            session.PartyGold = 1000;
            var shop = new RuntimeContainer { Capacity = 20, ContainerType = SaveGameContainerType.FixedWorldItem };
            var forSale = new RuntimeItem(LightCrossbowId, 50, 0);
            shop.Items.Add(forSale);
            typeof(InventoryMenu).GetField("_displayed", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(menu, shop);

            var buy = (Cysharp.Threading.Tasks.UniTask)typeof(InventoryMenu)
                .GetMethod("CompletePurchaseAsync", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(menu, new object[] {
                    forSale, session.ObjectInfo.GetById(LightCrossbowId), pack, 0, 100L,
                });

            Assert.AreEqual(Cysharp.Threading.Tasks.UniTaskStatus.Succeeded, buy.Status, "control: nothing asked, so the buy ends at once");
            Assert.AreEqual(900, session.PartyGold, "control: the crossbow was paid for");
            Assert.That(_cues, Is.EqualTo(new[] { ShopCue }));
        }

        /// <summary>
        /// A drink at the counter gulps its record's sound with its repeats (Ale: 64, two more —
        /// three gulps), before the effect (BuyItem @0x5b6d2). The port played it once, through a
        /// path no cue log saw (TASK-1097).
        /// </summary>
        [Test]
        public void ADrinkAtTheCounterGulpsItsSound() {
            InventoryMenu menu = Build(out GameSession session, out RuntimeContainer pack);
            session.SetObjectInfo(new ObjectInfoSet("O", new List<ObjectInfo> {
                new ObjectInfo("ale") { Number = 136, Name = "Ale", ObjectType = ObjectType.Drink,
                    SoundId = 64, SoundRepeat = 2 },
            }));
            session.PartyGold = 1000;
            var stats = new GameData.Resources.Character.ActorStat[16];
            for (var i = 0; i < stats.Length; i++) {
                stats[i] = new GameData.Resources.Character.ActorStat { Base = 20, Max = 60 };
            }
            session.SetActorStatsForTest(0, stats);
            session.SetActorConditionsForTest(0, new GameData.Resources.Character.ActorConditions());
            session.SetActiveParty(1, new byte[] { 0 });
            const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Instance;

            var drink = (Cysharp.Threading.Tasks.UniTask)typeof(InventoryMenu)
                .GetMethod("CompletePurchaseAsync", any).Invoke(menu, new object[] {
                    new RuntimeItem(136, 1, 0), session.ObjectInfo.GetById(136), pack, 0, 5L,
                });

            Assert.AreEqual(Cysharp.Threading.Tasks.UniTaskStatus.Succeeded, drink.Status, "control: the drink ends at once");
            Assert.AreEqual(995, session.PartyGold, "control: it was paid for and drunk");
            // ...and then, as any purchase, BUY 0x3c with the item's flight (purchased = 1 ->
            // transfer, the original's invui_handleItemDrag @0x57063). The port stopped at the gulps.
            Assert.That(_cues, Is.EqualTo(new[] { 64, ShopCue }));
        }

        /// <summary>
        /// Equipping by a drop on the paperdoll goes through Use_Item, whose equip arm falls through
        /// to the use sound (Use_Item @0x58cbd -> 490-492). No shipped weapon or armour carries one,
        /// so only modded data hears it (TASK-1129 row 15).
        /// </summary>
        [Test]
        public void EquippingOnThePaperdollPlaysTheItemsUseSound() {
            InventoryMenu menu = Build(out GameSession session, out RuntimeContainer pack);
            session.ObjectInfo.GetById(LightCrossbowId).SoundId = 99;
            pack.Items.Add(new RuntimeItem(LightCrossbowId, 100, 0));
            const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Instance;
            var layout = (InventoryLayout)typeof(InventoryMenu).GetProperty("Layout", any).GetValue(menu);
            Rect zone = MemberEquip.PaperdollDropZone(layout.PaperdollBox);

            bool consumed = (bool)typeof(InventoryMenu).GetMethod("EquipOnPaperdollDrop", any)
                .Invoke(menu, new object[] { pack.Items.Count - 1, zone.center });

            Assert.IsTrue(consumed, "control: the drop equipped it");
            Assert.That(_cues, Is.EqualTo(new[] { 99 }));
        }

        private sealed class RecordingDialogs : NoOpDialogs {
            public readonly List<int> Shown = new();
            public override Cysharp.Threading.Tasks.UniTask<int> ShowById(int id,
                System.Threading.CancellationToken ct = default) {
                Shown.Add(id);
                return base.ShowById(id, ct);
            }
        }

        /// <summary>
        /// No room, no price: the original checks the buyer's room before it names one and
        /// refuses with 0x1b7748 at Var 0 = 0 (BuyItem @0x5b6d2). The port quoted the price first and
        /// only refused after the offer was accepted (TASK-1093).
        /// </summary>
        [Test]
        public void ABuyWithNoRoomIsRefusedBeforeThePriceIsNamed() {
            var dialogs = new RecordingDialogs();
            InventoryMenu menu = Build(out GameSession session, out RuntimeContainer pack, dialogs);
            pack.Capacity = 1;
            pack.Items.Add(new RuntimeItem(LightBowstringId, 1, 0));   // full by count
            session.PartyGold = 1000;
            var shop = new RuntimeContainer { Capacity = 20, ContainerType = SaveGameContainerType.FixedWorldItem };
            shop.Items.Add(new RuntimeItem(LightCrossbowId, 50, 0));
            const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(InventoryMenu).GetField("_displayed", any).SetValue(menu, shop);

            var buy = (Cysharp.Threading.Tasks.UniTask)typeof(InventoryMenu)
                .GetMethod("BuyTransactionAsync", any).Invoke(menu, new object[] { 0, pack, 0 });

            Assert.AreEqual(Cysharp.Threading.Tasks.UniTaskStatus.Succeeded, buy.Status, "control: the buy ends at once");
            Assert.AreEqual(1000, session.PartyGold, "control: nothing was paid");
            CollectionAssert.DoesNotContain(dialogs.Shown, 1800023, "the offer (ddx 1800023) must not be made to a buyer with no room");
        }

        /// <summary>
        /// TASK-1152 row 6: an item the shopkeeper has made unavailable (a haggle gone wrong writes -1
        /// into the price list) is refused before the room check, and silently: BuyItem returns 0 at
        /// The original's BuyItem @0x5b6d2, ahead of the no-room line, and the drag shows nothing for it.
        /// </summary>
        [Test]
        public void AnUnavailableItemOnAFullBuyerSaysNothing() {
            var dialogs = new RecordingDialogs();
            InventoryMenu menu = Build(out GameSession session, out RuntimeContainer pack, dialogs);
            pack.Capacity = 1;
            pack.Items.Add(new RuntimeItem(LightBowstringId, 1, 0));   // full by count
            session.PartyGold = 1000;
            var shop = new RuntimeContainer { Capacity = 20, ContainerType = SaveGameContainerType.FixedWorldItem };
            shop.Items.Add(new RuntimeItem(LightCrossbowId, 50, 0));
            const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(InventoryMenu).GetField("_displayed", any).SetValue(menu, shop);
            ((Dictionary<int, long>)typeof(InventoryMenu).GetField("_shopPrices", any).GetValue(menu))[LightCrossbowId] = -1;
            // The no-room line writes its Var 0 (0) into global 30000 before it resolves the record;
            // this fixture has no dialog text, so that write is what shows the line was raised.
            session.SetGlobalValue(30000, 77);

            var buy = (Cysharp.Threading.Tasks.UniTask)typeof(InventoryMenu)
                .GetMethod("BuyTransactionAsync", any).Invoke(menu, new object[] { 0, pack, 0 });

            Assert.AreEqual(Cysharp.Threading.Tasks.UniTaskStatus.Succeeded, buy.Status, "control: the buy ends at once");
            CollectionAssert.IsEmpty(dialogs.Shown);
            Assert.AreEqual(77, session.GetGlobalValue(30000), "no 'not enough room' line was raised");
            Assert.AreEqual(1000, session.PartyGold);
        }

        private InventoryMenu Build(out GameSession session, out RuntimeContainer pack,
            BakAgain.UI.IDialogManager dialogs = null) {
            session = new GameSession();
            session.SetObjectInfo(new ObjectInfoSet("O", new List<ObjectInfo> {
                new ObjectInfo("bowstring") {
                    Number = LightBowstringId, Name = "Light Bowstring", InventorySlots = 1,
                    ObjectType = ObjectType.BowString, Flags = ObjectFlags.ConsumedOnUse,
                    SoundId = BowstringCue,
                },
                new ObjectInfo("crossbow") {
                    Number = LightCrossbowId, Name = "Light Crossbow", InventorySlots = 2,
                    ObjectType = ObjectType.Crossbow,
                },
            }));
            pack = new RuntimeContainer { Capacity = 20, ContainerType = SaveGameContainerType.Inventory };

            _go = new GameObject("ItemUseCueUnderTest");
            var document = _go.AddComponent<UIDocument>();
            _panelSettings = BakAgain.Tests.TestSupport.TestPanelSettings.Create();
            document.panelSettings = _panelSettings;
            var menu = _go.AddComponent<InventoryMenu>();
            menu.Construct(session, new NoOpResources(), new NoOpNavigator(),
                new BakAgain.Core.Services.DialogExecutor(
                    new Microsoft.Extensions.Logging.Abstractions.NullLogger<BakAgain.Core.Services.DialogExecutor>(),
                    session, new BakAgain.Core.Services.GameClock(session)),
                dialogs ?? new NoOpDialogs());
            const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(InventoryMenu).GetField("_displayed", any).SetValue(menu, pack);
            VisualElement stage = document.rootVisualElement;
            typeof(InventoryMenu).GetField("_stage", any).SetValue(menu, stage);
            // The crossbow's cell is where the bowstring is dropped.
            stage.Add(new VisualElement {
                name = "item_slot_1",
                style = { position = Position.Absolute, left = 0, top = 0, width = 2000, height = 2000 },
            });
            stage.panel.GetType().GetMethod("ValidateLayout",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?.Invoke(stage.panel, null);
            return menu;
        }

        [Test]
        public void ABowstringSpentOnACrossbowStillMakesItsSound() {
            InventoryMenu menu = Build(out _, out RuntimeContainer pack);
            pack.Items.Add(new RuntimeItem(LightBowstringId, 1, 0));
            pack.Items.Add(new RuntimeItem(LightCrossbowId, 50, 0));
            const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Instance;

            bool used = (bool)typeof(InventoryMenu).GetMethod("UseOnItemDrop", any)
                .Invoke(menu, new object[] { 0, Vector2.zero });

            Assert.IsTrue(used, "control: the drop is a use on the crossbow");
            Assert.AreEqual(1, pack.Items.Count, "control: the bowstring was spent");
            Assert.That(_cues, Is.EqualTo(new[] { BowstringCue }),
                "the spent bowstring's own sound, not the sound of whatever moved into its slot");
        }
    }
}
