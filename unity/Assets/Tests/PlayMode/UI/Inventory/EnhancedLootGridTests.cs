namespace BakAgain.Tests.PlayMode.UI.Inventory {
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using BakAgain.Core;
    using BakAgain.UI.Inventory;
    using GameData.Resources.Data;
    using GameData.Resources.Inventory;
    using GameData.Resources.Layout;
    using GameData.Resources.Object;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// The Enhanced side-by-side loot (TASK-944): the pack beside the portraits and the loot beside the
    /// container window, at the size items have on every other screen (TASK-1262, owner 2026-12-13): three
    /// columns of loot, two of paperdoll and two of pack, scrolling when a side holds more.
    /// </summary>
    public class EnhancedLootGridTests {
        private const byte Rock = 1, Sword = 2, Armour = 3;
        private static readonly DesignFrame Frame = new() { Width = 1600, Height = 1200 };

        private static readonly ObjectInfoSet Objects = new("objects", new List<ObjectInfo> {
            new("rock") { Number = Rock, InventorySlots = 1, MaxAmount = 1 },
            new("sword") { Number = Sword, InventorySlots = 2, MaxAmount = 1, ObjectType = GameData.ObjectType.Sword },
            new("armour") { Number = Armour, InventorySlots = 4, MaxAmount = 1 },
        });

        private static RuntimeContainer Member() =>
            new() { ContainerType = SaveGameContainerType.Inventory, Capacity = 24 };

        private static RuntimeContainer Chest(int capacity = 200) =>
            new() { ContainerType = SaveGameContainerType.Chest, Capacity = capacity };

        /// <summary>Hands items over one at a time while the original's room test lets them in, sorted
        /// as the screen sorts before every render. Returns how many went in.</summary>
        private static int Fill(RuntimeContainer c, params byte[] ids) {
            int taken = 0;
            foreach (byte id in ids) {
                var item = new RuntimeItem(id, 1, 0);
                if (!InventoryTransfer.HasRoomFor(c, item, Objects)) continue;
                c.Items.Add(item);
                taken++;
            }
            InventoryOrder.Consolidate(c, Objects, c.ContainerType == SaveGameContainerType.Inventory);
            return taken;
        }

        private static VisualElement Render(RuntimeContainer c, InventoryLayoutMode mode, bool sideBySide,
            ItemGridRenderer renderer = null) {
            var root = new VisualElement();
            (renderer ?? new ItemGridRenderer()).Render(root, c, Objects, resources: null, onSlotPicked: null,
                mode, new InventoryLayout(), Frame, sideBySide: sideBySide);
            return root;
        }

        private static int Cells(VisualElement root, int count) =>
            Enumerable.Range(0, count).Count(i => root.Q($"item_slot_{i}") != null);

        [Test]
        public void BothSides_FitTheItemFieldAtFullSize() {
            ItemGridRenderer pack = new(), loot = new();
            Render(Member(), InventoryLayoutMode.Member, sideBySide: true, pack);
            Render(Chest(), InventoryLayoutMode.Loot, sideBySide: true, loot);
            var layout = new InventoryLayout();

            Assert.AreEqual(3, (int)(loot.ContentRect.width / layout.GridArea.Grid.CellWidth.Value), "three columns of loot");
            const float gapShare = 0.026f; // InventoryMenu.HalfGapShare, the frame's middle bar
            Assert.LessOrEqual(pack.ContentRect.width + loot.ContentRect.width,
                layout.FullItemsBox.Width.Value * (1f - gapShare), "no shrinking to fit across");
            Assert.LessOrEqual(pack.ContentRect.height, layout.FullItemsBox.Height.Value, "nor down");
        }

        [Test]
        public void AFullPack_ShowsEveryItemTheRuleTook_ByScrolling() {
            RuntimeContainer pack = Member();
            int taken = Fill(pack, Armour, Armour, Armour, Sword, Sword, Sword, Rock, Rock, Rock, Rock, Rock,
                Rock, Rock, Rock);
            var renderer = new ItemGridRenderer();
            VisualElement root = Render(pack, InventoryLayoutMode.Member, sideBySide: true, renderer);

            Assert.AreEqual(taken, Cells(root, taken), "an item the rule took is never off the grid");
            Assert.AreEqual(4, renderer.ShelfVisibleRows);
            Assert.Greater(renderer.ShelfRows, 4, "the rest is below, on the strip");
        }

        /// <summary>TASK-1074: the equipped items stay in view beside the pack, scrolled or not.</summary>
        [Test]
        public void TheEquippedItems_StandBesideThePack_AndDoNotScroll() {
            RuntimeContainer pack = Member();
            Fill(pack, Enumerable.Repeat(Rock, 20).ToArray());
            pack.Items.Insert(0, new RuntimeItem(Sword, 100, (ushort)GameData.ItemFlags.Equipped));
            var renderer = new ItemGridRenderer();
            VisualElement root = Render(pack, InventoryLayoutMode.Member, sideBySide: true, renderer);

            VisualElement worn = root.Q("item_slot_0");
            Assert.AreEqual(ItemGridRenderer.PaperdollHostName, worn.parent.name, "on the paperdoll");
            Assert.IsNotNull(renderer.ShelfContent, "control: the pack scrolls");
            Assert.IsFalse(renderer.ShelfContent.Contains(worn));
            Assert.AreEqual(new InventoryLayout().GridArea.Left.Value, renderer.ContentRect.xMin, 0.01f,
                "and the panel's frame takes it in");
        }

        [Test]
        public void LootThatFits_DoesNotScroll_AndLootThatDoesNot_HidesNothing() {
            RuntimeContainer chest = Chest();
            Fill(chest, Enumerable.Repeat(Rock, 12).ToArray());
            var renderer = new ItemGridRenderer();
            Render(chest, InventoryLayoutMode.Loot, sideBySide: true, renderer);
            Assert.IsNull(renderer.ShelfContent, "twelve one-slot items fill three columns of four");

            // Past even the original's 28 slots: nine suits of armour are 36.
            RuntimeContainer crammed = Chest();
            for (int i = 0; i < 9; i++) crammed.Items.Add(new RuntimeItem(Armour, 1, 0));
            VisualElement root = Render(crammed, InventoryLayoutMode.Loot, sideBySide: true, renderer);
            Assert.AreEqual(9, Cells(root, 9), "every item in the container is on the strip");
            Assert.AreEqual(18, renderer.ShelfRows);
        }

        [Test]
        public void AnEmptyContainer_StillHasItsPanel() {
            var renderer = new ItemGridRenderer();
            Render(Chest(), InventoryLayoutMode.Loot, sideBySide: true, renderer);
            Assert.Greater(renderer.ContentRect.width, 0f);
        }

        // ---- the swap (part 1) ----------------------------------------------------------------

        [Test]
        public void TheLootIsOnTheContainerWindowsSide_ThePackOnThePortraits() {
            var go = new GameObject("InventoryMenuUnderTest");
            try {
                var menu = go.AddComponent<InventoryMenu>();
                const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Instance;
                var stage = new VisualElement();
                typeof(InventoryMenu).GetField("_stage", any).SetValue(menu, stage);
                typeof(InventoryMenu).GetMethod("EnsureHalves", any).Invoke(menu, null);
                var loot = (VisualElement)typeof(InventoryMenu).GetField("_lootHalf", any).GetValue(menu);
                var pack = (VisualElement)typeof(InventoryMenu).GetField("_packHalf", any).GetValue(menu);

                // The Enhanced bar puts the container window bottom left and the portraits in a column
                // on the right (EnhancedInventoryLayout, .enhanced-inv__bar / __portraits).
                Assert.Less(loot.style.left.value.value, pack.style.left.value.value);
            } finally {
                Object.DestroyImmediate(go);
            }
        }
    }
}
