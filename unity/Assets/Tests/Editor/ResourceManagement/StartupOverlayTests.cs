namespace BakAgain.Tests.Editor.ResourceManagement {
    using BakAgain.ResourceManagement;
    using System.Linq;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;

    /// <summary>TASK-1121: a STARTUP.json override names only the containers it changes, by their location.</summary>
    public class StartupOverlayTests {
        private static JObject Container(int zone, int x, int y, int actor, params int[] items) {
            var list = new JArray();
            foreach (int id in items) list.Add(new JObject { ["ObjectId"] = id, ["Variable"] = 1, ["ItemFlags"] = 0 });
            return new JObject {
                ["Location"] = new JObject { ["Zone"] = zone, ["MinChapter"] = 0, ["MaxChapter"] = 10, ["WorldItemId"] = 0, ["X"] = x, ["Y"] = y, ["ActorNumber"] = actor },
                ["ContainerType"] = "Inventory", ["NumberOfItems"] = items.Length, ["Capacity"] = 24, ["Items"] = list,
            };
        }

        private static JObject Save(params JObject[] zones) =>
            new JObject { ["Data"] = new JObject { ["ZoneContainerStateData"] = new JObject { ["Zones"] = new JArray(zones) } } };

        private static JObject Zone(int n, params JObject[] containers) =>
            new JObject { ["ZoneNumber"] = n, ["Containers"] = new JArray(containers) };

        private static JArray Containers(JObject save, int zone) =>
            (JArray)save["Data"]["ZoneContainerStateData"]["Zones"][zone]["Containers"];

        [Test]
        public void AContainerNamedByItsLocationIsReplacedAndTheOthersStay() {
            JObject baseline = Save(Zone(0, Container(0, 1, 0, 1, 48, 18), Container(0, 2, 0, 2, 72)));
            // Only Owyn's pack (location 2,0 actor 2), listed alone: index 0 of the overlay.
            JObject overlay = Save(Zone(0, Container(0, 2, 0, 2, 5, 6, 7)));
            overlay["Data"]["ZoneContainerStateData"]["Zones"][0]["Containers"][0]["NumberOfItems"]?.Parent.Remove();

            StartupOverlay.MergeContainersByLocation(baseline, overlay);
            baseline.Merge(overlay);

            JArray c = Containers(baseline, 0);
            Assert.AreEqual(2, c.Count);
            Assert.AreEqual(48, (int)c[0]["Items"][0]["ObjectId"], "Locklear's pack is untouched");
            Assert.AreEqual(2, (int)c[0]["NumberOfItems"]);
            Assert.AreEqual(new[] { 5, 6, 7 }, c[1]["Items"].Select(i => (int)i["ObjectId"]));
            Assert.AreEqual(3, (int)c[1]["NumberOfItems"], "the count follows the listed items");
        }

        [Test]
        public void AFieldOfAContainerMergesWithoutReplacingItsItems() {
            JObject baseline = Save(Zone(0, Container(0, 1, 0, 1, 48, 18)));
            JObject overlay = Save(Zone(0, new JObject {
                ["Location"] = Container(0, 1, 0, 1)["Location"], ["Capacity"] = 30 }));

            StartupOverlay.MergeContainersByLocation(baseline, overlay);
            baseline.Merge(overlay);

            JObject c = (JObject)Containers(baseline, 0)[0];
            Assert.AreEqual(30, (int)c["Capacity"]);
            Assert.AreEqual(2, ((JArray)c["Items"]).Count);
        }

        [Test]
        public void AZoneIsFoundByItsNumberAndANewLocationIsAdded() {
            JObject baseline = Save(Zone(0, Container(0, 1, 0, 1, 48)), Zone(3, Container(3, 5, 5, 0, 9)));
            JObject overlay = Save(Zone(3, Container(3, 6, 6, 0, 11)));

            StartupOverlay.MergeContainersByLocation(baseline, overlay);
            baseline.Merge(overlay);

            Assert.AreEqual(1, Containers(baseline, 0).Count, "zone 0 is not touched by the overlay's first zone");
            JArray z3 = Containers(baseline, 1);
            Assert.AreEqual(2, z3.Count);
            Assert.AreEqual(11, (int)z3[1]["Items"][0]["ObjectId"]);
        }

        [Test]
        public void AWholeDocumentGivesItself() {
            JObject whole = Save(Zone(0, Container(0, 1, 0, 1, 48, 18), Container(0, 2, 0, 2, 72)));
            JObject baseline = (JObject)whole.DeepClone();
            JObject overlay = (JObject)whole.DeepClone();

            StartupOverlay.MergeContainersByLocation(baseline, overlay);
            baseline.Merge(overlay);

            Assert.IsTrue(JToken.DeepEquals(whole, baseline));
        }
    }
}
