namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using System.Collections.Generic;
    using BakAgain.World.Encounters;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>
    /// The acting-cell ring is redrawn every time it moves; it reuses one material and frees it with the
    /// overlay (TASK-1306: a new one per redraw leaked about 30 materials a fight).
    /// </summary>
    public class ArenaRingKeepsOneMaterialTests {
        [UnityTest]
        public IEnumerator TheRingReusesOneMaterialAndFreesItWithTheOverlay() {
            int before = Resources.FindObjectsOfTypeAll<Material>().Length;
            var go = new GameObject("Arena");
            int cell = 0;
            ArenaGridOverlay overlay = go.AddComponent<ArenaGridOverlay>();
            overlay.Bind(() => new List<(long, long, long, long, ArenaOverlayKind)>(), () => false,
                actingCellSegments: () => new List<(long, long, long, long, ArenaOverlayKind)> {
                    (cell, 0, cell + 1, 0, ArenaOverlayKind.ActingCell),
                });
            for (cell = 0; cell < 10; cell++) {
                yield return null;   // Update redraws the ring at the new cell
            }
            Assert.AreEqual(before + 1, Resources.FindObjectsOfTypeAll<Material>().Length, "ten redraws, one material");

            Object.Destroy(go);
            yield return null;
            Assert.AreEqual(before, Resources.FindObjectsOfTypeAll<Material>().Length, "freed with the overlay");
        }
    }
}
