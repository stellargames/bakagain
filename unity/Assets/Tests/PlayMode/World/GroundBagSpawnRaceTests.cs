namespace BakAgain.Tests.PlayMode.World {
    using BakAgain.ResourceManagement;
    using BakAgain.Tests.Editor.Core.Fixtures;
    using BakAgain.Tests.TestSupport;
    using BakAgain.World;
    using BakAgain.World.Converters;
    using BakAgain.World.Rendering;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Data;
    using GameData.Resources.Image;
    using GameData.Resources.Inventory;
    using GameData.Resources.World;
    using NUnit.Framework;
    using ResourceExtraction;
    using ResourceExtraction.Extractors;
    using System.Collections;
    using System.Linq;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    /// <summary>
    /// TASK-1207: a bag's model loads asynchronously, and the service only recorded it once loaded. A bag
    /// taken back (or a zone left) during the load left an object nothing could find or remove.
    /// </summary>
    [RequiresShippedGameData]
    public class GroundBagSpawnRaceTests {
        /// <summary>The real images, a few frames late, as the first load of a session is.</summary>
        private sealed class Slow : IResourceProviderService {
            private readonly IResourceProviderService _real;
            public Slow(IResourceProviderService real) => _real = real;

            public async UniTask<T> LoadAssetAsync<T>(object key, object owner) where T : class {
                for (int i = 0; i < 5; i++) await UniTask.Yield();
                return await _real.LoadAssetAsync<T>(key, owner);
            }

            public void ReleaseAssets(object owner) => _real.ReleaseAssets(owner);
        }

        private static ZoneTableEntry SpriteEntry(out FakeResourceProviderService resources) {
            var provider = ResourceProviderFactory.CreateResourceProvider(BakResourceSettings.GamePath);
            var table = provider.GetResource<ZoneTable>("Z01.TBL");
            ZoneTableExtractor.StampTextureKeys(table, "Z01.TBL", provider);
            ZoneTableEntry entry = table.Entries.First(e => e.Dat != null
                && TblMeshConverter.FindSpriteBFace(e.Dat) is { TextureBitmap: { Length: > 0 } }
                && WorldEntityClassifier.Classify(e.Dat.IsUnbounded, e.Dat.IsDepthSorted, e.Dat.EntityType,
                    TblMeshConverter.HasPolygonGeometry(e.Dat), true) == WorldEntityKind.Sprite);
            string key = TblMeshConverter.FindSpriteBFace(entry.Dat).TextureBitmap;
            string setName = key[..key.IndexOf('#')];
            resources = new FakeResourceProviderService();
            resources.Register(setName, provider.GetResource<ImageSet>(setName));
            return entry;
        }

        private static int Bags(Transform root) =>
            root.GetComponentsInChildren<Transform>(true).Count(t => t.name.StartsWith("DroppedBag"));

        [UnityTest]
        public IEnumerator ABagTakenBackWhileItLoadsLeavesNothingBehind() => UniTask.ToCoroutine(async () => {
            ZoneTableEntry entry = SpriteEntry(out FakeResourceProviderService resources);
            var ctx = WorldEntityRenderContext.Create(new Color[256], new WorldRenderProfile());
            ctx.ResourceProvider = new Slow(resources);
            var root = new GameObject("GroundBagRace");
            try {
                var service = new GroundBagService(new NullLogger<GroundBagService>());
                service.SetZone(1, entry, entry.Index, ctx, null, root.transform);
                var bag = new RuntimeContainer { Zone = 1, X = 100, Y = 100, ContainerType = SaveGameContainerType.Bag };
                var control = new RuntimeContainer { Zone = 1, X = 200, Y = 200, ContainerType = SaveGameContainerType.Bag };

                UniTask spawn = service.SpawnAsync(bag);   // the first load of the session: not cached
                Assert.IsFalse(spawn.Status.IsCompleted(), "the fixture: the model is still loading");
                service.Despawn(bag);   // taken back before its model loaded
                await spawn;
                await UniTask.Yield();   // Object.Destroy lands at the end of the frame
                Assert.AreEqual(0, Bags(root.transform), "the bag taken back is not drawn");

                await service.SpawnAsync(control);
                Assert.AreEqual(1, Bags(root.transform), "control: a bag left alone is drawn");
                service.Despawn(control);
                await UniTask.Yield();
                Assert.AreEqual(0, Bags(root.transform), "control: a drawn bag is removed");
            } finally {
                Object.DestroyImmediate(root);
                ctx.Dispose();
            }
        });
    }
}
