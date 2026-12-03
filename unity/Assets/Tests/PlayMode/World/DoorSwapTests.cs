namespace BakAgain.Tests.PlayMode.World {
    using BakAgain.ResourceManagement;
    using BakAgain.ResourceManagement.Loaders;
    using BakAgain.Tests.Editor.Core.Fixtures;
    using BakAgain.Tests.TestSupport;
    using BakAgain.World;
    using BakAgain.World.Collision;
    using BakAgain.World.Converters;
    using BakAgain.World.Rendering;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.World;
    using NUnit.Framework;
    using ResourceExtraction;
    using System.Collections;
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    /// <summary>
    /// A door turned 90 degrees keeps its doorway across the wall however often it is opened and shut
    /// (forum p140, TASK-1179). Sar-Sargoth's door at (716000, 720800) faces east (rotation 49152):
    /// opened, shut and opened again, its floor came back turned north-south, because the shape
    /// rebuilt by the first swap carried rotation 0 and the second swap laid the floor along it. The
    /// party stood before an open door and bumped on every step.
    /// </summary>
    [RequiresShippedGameData]
    public class DoorSwapTests {
        private const int DoorX = 716000, DoorY = 720800;
        private const ushort East = 49152;

        [UnityTest]
        public IEnumerator AnOpenedShutAndReopenedDoorKeepsItsDoorwayAcrossTheWall() => UniTask.ToCoroutine(async () => {
            var provider = ResourceProviderFactory.CreateResourceProvider(BakResourceSettings.GamePath);
            var table = provider.GetResource<ZoneTable>("Z12.TBL");
            ZoneTableEntry open = table.Entries[DoorMechanics.OpenShapeId];
            var root = new GameObject("DoorSwap");
            var ctx = WorldEntityRenderContext.Create(new Color[256], new WorldRenderProfile());
            ctx.ResourceProvider = new FakeResourceProviderService();
            var loader = new WorldModelLoader(table, ctx);
            try {
                var collision = new ProximityWorld(
                    new List<ProximityRecord> { new(open, DoorX, DoorY, 0, East) }, null);
                var doors = new DoorVisualService();
                doors.SetZone(table, ctx, loader, root.transform, collision);
                GameObject door = await WorldEntityBuilder.Build(open, DoorMechanics.OpenShapeId,
                    BakCoordinateConverter.ConvertPosition(DoorX, DoorY, 0),
                    BakCoordinateConverter.ConvertRotation(0, 0, East),
                    root.transform, root.transform, ctx, loader, East);
                Assert.IsTrue(PassesEastWest(collision), "control: the door as the zone builds it");

                door = await doors.SwapAsync(door.GetComponent<WorldEntity>(), false);
                door = await doors.SwapAsync(door.GetComponent<WorldEntity>(), true);

                Assert.IsTrue(PassesEastWest(collision), "the reopened doorway does not cross the wall");
                Assert.AreEqual(East, door.GetComponent<WorldEntity>().RotationZ, "the rebuilt door lost its rotation");
            } finally {
                loader.Dispose();
                Object.Destroy(root);
                ctx.Dispose();
            }
        });

        // Floor 150 east and west of the door's centre and none 150 north: the doorway runs east-west.
        private static bool PassesEastWest(ProximityWorld collision) {
            collision.BuildCandidates(DoorX, DoorY, 2);
            return Walkable(collision, DoorX + 150, DoorY) && Walkable(collision, DoorX - 150, DoorY)
                && !Walkable(collision, DoorX, DoorY + 150);
        }

        private static bool Walkable(ProximityWorld collision, int x, int y) =>
            collision.TryScan(x, y, out int kind, out _) && ProximityWorld.IsWalkableKind(kind);
    }
}
