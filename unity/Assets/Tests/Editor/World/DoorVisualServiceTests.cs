namespace BakAgain.Tests.Editor.World {
    using BakAgain.World;
    using BakAgain.World.Rendering;
    using NUnit.Framework;
    using UnityEngine;

    /// <summary>
    /// The zone root is destroyed at the END of the frame, after a zone rebuilt from cache has
    /// already published its context. The old root's teardown must not revoke the new context, or
    /// every door opened afterwards stays without a doorway floor (Cavall Run, 2026-09-23).
    /// </summary>
    public class DoorVisualServiceTests {
        [Test]
        public void AStaleTeardownDoesNotRevokeTheNewZone() {
            var oldZone = WorldEntityRenderContext.Create(new Color[256], new WorldRenderProfile());
            var newZone = WorldEntityRenderContext.Create(new Color[256], new WorldRenderProfile());
            var doors = new DoorVisualService();

            doors.SetZone(null, oldZone, null, null);
            doors.SetZone(null, newZone, null, null);
            doors.ClearZone(oldZone);
            Assert.IsTrue(doors.HasZone, "the old root's late teardown wiped the new zone's context");

            doors.ClearZone(newZone);
            Assert.IsFalse(doors.HasZone, "control: the zone's own teardown still revokes it");

            oldZone.Dispose();
            newZone.Dispose();
        }

        // A door left open in a save is built in the open shape (passable) and must also stand on the
        // open frame: worlddoor_load_door_records writes stateWord 7 for it (WORLDDOR.C:49-52), and the
        // renderer draws face stateWord % 8. It stood on frame 0, drawn shut (forum p114, TASK-1156).
        [Test]
        public void ADoorBuiltOpenStandsOnTheOpenFrame_AndOneBuiltShutOnTheFirst() {
            var open = new GameObject("door");
            var shut = new GameObject("door");
            foreach (var go in new[] { open, shut }) {
                go.AddComponent<MeshRenderer>();
                go.AddComponent<WorldMeshFrames>().Initialise(new Material[8], new[] { 0, 1, 2, 3, 4, 5, 6, 7 });
            }

            DoorVisualService.SeedBuilt(open, GameData.Resources.World.DoorMechanics.OpenShapeId);
            DoorVisualService.SeedBuilt(shut, GameData.Resources.World.DoorMechanics.ClosedShapeId);

            Assert.AreEqual(7, open.GetComponent<WorldMeshFrames>().Frame);
            Assert.AreEqual(0, shut.GetComponent<WorldMeshFrames>().Frame);
            Object.DestroyImmediate(open);
            Object.DestroyImmediate(shut);
        }
    }
}
