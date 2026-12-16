namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using BakAgain.World.Encounters;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>
    /// An actor's billboard meshes are its own and go with it (TASK-1306: a wanderer that came and went left
    /// a mesh in the zone every time, until the zone unloaded).
    /// </summary>
    public class ActorFreesItsMeshesTests {
        [UnityTest]
        public IEnumerator DestroyingTheActorFreesTheMeshItWasBuiltWith() {
            var go = new GameObject("Encounter actor");
            var mesh = new Mesh { name = "BillboardQuad" };
            go.AddComponent<DirectionalSprite>().Bind(null, null, null, "", 0, 0, 0, 0, 0, 0, mesh, null, Vector3.one);

            Object.Destroy(go);
            yield return null;
            Assert.IsTrue(mesh == null, "the mesh went with the actor");
        }
    }
}
