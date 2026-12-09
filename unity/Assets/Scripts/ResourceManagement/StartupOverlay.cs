namespace BakAgain.ResourceManagement {
    using Newtonsoft.Json.Linq;

    /// <summary>
    /// A mod's <c>GAM/STARTUP.json</c> is merged onto the game's own STARTUP.GAM (TASK-1121, forum p=67): it may
    /// name only what it changes. The general merge (<see cref="OverrideJsonMerge"/>) goes key by key and arrays
    /// index by index, which is useless for the containers: a party pack, a chest or a shop is one of ~2,700, so
    /// a container is found by its <c>Location</c> instead, and a zone by its <c>ZoneNumber</c>.
    /// </summary>
    internal static class StartupOverlay {
        /// <summary>
        /// Merge the overlay's zones and containers into <paramref name="baseline"/> by key, and take them out of
        /// <paramref name="overlay"/> so the general merge that follows does not apply them a second time by index.
        /// A matched container merges key by key, except <c>Items</c>, which replaces the list (and sets
        /// <c>NumberOfItems</c> to its length unless the container names one). An unmatched one is added.
        /// </summary>
        internal static void MergeContainersByLocation(JObject baseline, JObject overlay) {
            if (!(overlay.SelectToken("Data.ZoneContainerStateData.Zones") is JArray zones)
                || !(baseline.SelectToken("Data.ZoneContainerStateData.Zones") is JArray shippedZones)) {
                return;
            }
            foreach (JObject zone in zones.Children<JObject>()) {
                JObject shippedZone = Find(shippedZones, z => JToken.DeepEquals(z["ZoneNumber"], zone["ZoneNumber"]));
                if (shippedZone == null) {
                    shippedZones.Add(zone.DeepClone());
                    continue;
                }
                if (!(zone["Containers"] is JArray containers)) {
                    continue;
                }
                JArray shipped = shippedZone["Containers"] as JArray ?? (JArray)(shippedZone["Containers"] = new JArray());
                foreach (JObject container in containers.Children<JObject>()) {
                    var copy = (JObject)container.DeepClone();
                    if (copy["Items"] is JArray items && copy["NumberOfItems"] == null) {
                        copy["NumberOfItems"] = items.Count;
                    }
                    JObject match = Find(shipped, c => JToken.DeepEquals(c["Location"], copy["Location"]));
                    if (match == null) {
                        shipped.Add(copy);
                        continue;
                    }
                    if (copy["Items"] != null) {
                        match["Items"] = copy["Items"];
                        copy.Remove("Items");
                    }
                    match.Merge(copy);
                }
            }
            ((JObject)overlay["Data"]["ZoneContainerStateData"]).Remove("Zones");
        }

        private static JObject Find(JArray array, System.Func<JObject, bool> match) {
            foreach (JObject o in array.Children<JObject>()) {
                if (match(o)) return o;
            }
            return null;
        }
    }
}
