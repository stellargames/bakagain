namespace BakAgain.Tests.PlayMode.UI.Inventory {
    using BakAgain.Tests.TestSupport;
    using BakAgain.Core;
    using BakAgain.UI.Inventory;
    using GameData.Resources.Character;
    using GameData.Resources.Data;
    using GameData.Resources.Inventory;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// During a fight the pack stays on whoever is acting.
    /// </summary>
    /// <remarks>
    /// The original's <c>inventoryScreen_run</c> @0x546f3 gates the portrait-switch arm on
    /// <c>(target != memberIdx) &amp;&amp; (bool_In_Combat == 0)</c>, so the original refuses it
    /// outright mid-combat. The port had no combat gate, so a player could open the acting
    /// character's pack and then rummage through anyone's (TASK-592).
    ///
    /// <para>SelectMember now has three modes — party, lock and combat — which is why the
    /// out-of-combat case is asserted alongside: a gate that refused every switch would pass a test
    /// that only checked the refusal.</para>
    /// </remarks>
    [TestFixture]
    public class CombatInventoryStaysOnTheActorTests {
        private const int PortraitSlot2Action = 3;   // REQ_INV's second portrait

        private GameObject _go;
        private PanelSettings _panelSettings;
        private GameSession _session;
        private InventoryMenu _menu;

        [SetUp]
        public void SetUp() {
            _go = new GameObject("CombatInventoryUnderTest");
            var document = _go.AddComponent<UIDocument>();
            _panelSettings = BakAgain.Tests.TestSupport.TestPanelSettings.Create();
            document.panelSettings = _panelSettings;

            _menu = _go.AddComponent<InventoryMenu>();
            _session = new GameSession();
            _menu.Construct(_session, new NoOpResources(), new NoOpNavigator(),
                new BakAgain.Core.Services.DialogExecutor(
                    new Microsoft.Extensions.Logging.Abstractions.NullLogger<
                        BakAgain.Core.Services.DialogExecutor>(),
                    _session, new BakAgain.Core.Services.GameClock(_session)),
                new NoOpDialogs());

            _session.SetActiveParty(3, new byte[] { 0, 1, 2 });
            for (var slot = 0; slot < 3; slot++) {
                _session.SetActorInventoryForTest(slot, new RuntimeContainer {
                    Capacity = 4,
                    ContainerType = SaveGameContainerType.Inventory,
                });
            }
        }

        [TearDown]
        public void TearDown() {
            if (_go != null) { Object.DestroyImmediate(_go); }
            if (_panelSettings != null) { Object.DestroyImmediate(_panelSettings); }
        }

        [Test]
        public void APortraitClickDuringAFightDoesNotSwitchMember() {
            _menu.SetMember(0);
            RuntimeContainer actingPack = _menu.DisplayedContainer;
            _menu.InCombat = true;

            _menu.PrimaryAction(PortraitSlot2Action);

            Assert.That(_menu.DisplayedContainer, Is.SameAs(actingPack));
            Assert.That(_menu.DisplayedContainer,
                Is.Not.SameAs(_session.GetActorInventory(1)));
        }

        [Test]
        public void OutOfAFightTheSameClickStillSwitches() {
            // The control. Without it a gate that refused every switch would look correct.
            _menu.SetMember(0);
            _menu.InCombat = false;

            _menu.PrimaryAction(PortraitSlot2Action);

            Assert.That(_menu.DisplayedContainer, Is.SameAs(_session.GetActorInventory(1)));
        }

        // Forum p213: a pad's LB and RB go round the party, and like a portrait not in a fight.
        [Test]
        public void APadsStepGoesRoundTheParty_ButNotInAFight() {
            // The step starts from the shown pack's owner, so this one needs real actors and owned packs.
            _session.Initialize(
                new BakAgain.Tests.Editor.Core.Fixtures.SaveGameBuilder()
                    .WithBackingBody().WithPartyActors()
                    .WithParty(new[] { "A", "B", "C" }, new byte[] { 0, 1, 2 }).Build(),
                GameSessionSource.NewGame);
            for (var slot = 0; slot < 3; slot++) {
                _session.SetActorInventoryForTest(slot, new RuntimeContainer {
                    Capacity = 4,
                    ContainerType = SaveGameContainerType.Inventory,
                    OwnerActorNumber = _session.PartyActors[slot].ActorNumber,
                });
            }
            _menu.SetMember(0);
            foreach ((int step, int member) in new[] { (1, 1), (1, 2), (1, 0), (-1, 2), (-1, 1) }) {
                _menu.OnPadStep(step);
                Assert.That(_menu.DisplayedContainer, Is.SameAs(_session.GetActorInventory(member)), $"{step} to {member}");
            }

            var drag = typeof(InventoryMenu).GetField("_dragSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            drag.SetValue(_menu, 0);
            _menu.OnPadStep(1);
            Assert.That(_menu.DisplayedContainer, Is.SameAs(_session.GetActorInventory(1)), "not with an item in hand");
            drag.SetValue(_menu, -1);

            _menu.InCombat = true;
            _menu.OnPadStep(1);
            Assert.That(_menu.DisplayedContainer, Is.SameAs(_session.GetActorInventory(1)));
        }

        // The drop uses the dragged item's place in the pack that is shown: another pack, another item.
        [Test]
        public void NoSwitchWhileAnItemIsDragged() {
            _menu.SetMember(0);
            var drag = typeof(InventoryMenu).GetField("_dragSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            drag.SetValue(_menu, 2);
            _menu.PrimaryAction(PortraitSlot2Action);
            Assert.That(_menu.DisplayedContainer, Is.SameAs(_session.GetActorInventory(0)));

            drag.SetValue(_menu, -1);
            _menu.PrimaryAction(PortraitSlot2Action);
            Assert.That(_menu.DisplayedContainer, Is.SameAs(_session.GetActorInventory(1)), "dropped: free again");
        }

        [Test]
        public void TheGateIsCombat_NotWhetherTheScreenWasOpenedFromOne() {
            // InCombat is cleared when the screen resets, so a pack opened in a fight and re-opened
            // from travel must switch again rather than staying stuck on the last acting member.
            _menu.SetMember(0);
            _menu.InCombat = true;
            _menu.PrimaryAction(PortraitSlot2Action);
            Assert.That(_menu.DisplayedContainer, Is.SameAs(_session.GetActorInventory(0)));

            _menu.InCombat = false;
            _menu.PrimaryAction(PortraitSlot2Action);

            Assert.That(_menu.DisplayedContainer, Is.SameAs(_session.GetActorInventory(1)));
        }
    }
}
