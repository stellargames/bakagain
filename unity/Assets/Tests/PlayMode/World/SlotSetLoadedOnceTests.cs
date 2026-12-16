namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using BakAgain.Tests.Editor.Core.Fixtures;
    using BakAgain.World.Encounters;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Image;
    using NUnit.Framework;
    using UnityEngine.TestTools;

    /// <summary>
    /// The arena's effect sprites resolve their picture through the slot chain FIGS.BMX, Z##SLOT1.BMX, ...
    /// Each set is loaded once for its image count, not once per sprite per redraw (TASK-1306: FIGS.BMX
    /// was loaded 1,318 times in one player's session).
    /// </summary>
    public class SlotSetLoadedOnceTests {
        [UnityTest]
        public IEnumerator EachSlotSetIsLoadedOnce() => UniTask.ToCoroutine(async () => {
            var resources = new FakeResourceProviderService();
            resources.Register("FIGS.BMX", Set("FIGS.BMX", 16));
            resources.Register("Z01SLOT1.BMX", Set("Z01SLOT1.BMX", 10));
            resources.RegisterMissing("Z01SLOT2.BMX");
            var builder = new EncounterActorSpriteBuilder(resources);
            var owner = new object();

            Assert.AreEqual("FIGS.BMX#2", await builder.SlotKeyAsync(1, 2, owner));
            Assert.AreEqual("FIGS.BMX#2", await builder.SlotKeyAsync(1, 2, owner));
            Assert.AreEqual(1, resources.LoadCalls, "FIGS.BMX once, however many sprites ask");

            Assert.AreEqual("Z01SLOT1.BMX#4", await builder.SlotKeyAsync(1, 20, owner));
            Assert.IsNull(await builder.SlotKeyAsync(1, 40, owner), "past the chain's end");
            Assert.IsNull(await builder.SlotKeyAsync(1, 40, owner));
            Assert.AreEqual(3, resources.LoadCalls, "FIGS, SLOT1 and the missing SLOT2, each once");
        });

        [UnityTest]
        public IEnumerator AFailedLoadIsTriedAgain() => UniTask.ToCoroutine(async () => {
            var resources = new FakeResourceProviderService();
            resources.Register("FIGS.BMX", Set("FIGS.BMX", 16));
            resources.RegisterFailure("FIGS.BMX", new System.OperationCanceledException());
            var builder = new EncounterActorSpriteBuilder(resources);
            var owner = new object();

            try {
                await builder.SlotKeyAsync(1, 2, owner);
            } catch (System.OperationCanceledException) {
                // a cancelled load may surface either way; what matters is the next call
            }
            Assert.AreEqual("FIGS.BMX#2", await builder.SlotKeyAsync(1, 2, owner), "a failed load is not remembered as an empty set");
        });

        private static ImageSet Set(string id, int count) {
            var set = new ImageSet(id);
            for (int i = 0; i < count; i++) {
                set.Images.Add(new BmImage($"{id}#{i}"));
            }
            return set;
        }
    }
}
