namespace BakAgain.Tests.PlayMode.World {
    using BakAgain.World.Encounters;
    using NUnit.Framework;
    using UnityEngine;

    /// <summary>
    /// Combat_AnimateProjectileToTarget yaws the projectile toward its target (@0x2236d) and draws a
    /// ground shadow under it (worldRender_combatGridSprite, @0x2271e). The port's arrow
    /// flew at identity rotation, end-on to the arena camera, and without a shadow (TASK-1008).
    /// </summary>
    public class ProjectileHeadingTests {
        [Test]
        public void TheProjectileFacesItsTargetAndItsShadowRunsOnTheGround() {
            var shot = new GameObject("shot");
            var shadow = new GameObject("shadow");
            try {
                var from = new Vector3(0f, 2f, 0f);
                var to = new Vector3(4f, 2f, 3f);

                shot.AddComponent<ProjectileFlight>().Play(from, to, shadow: shadow.transform, groundY: 0f);

                Assert.That(Vector3.Angle(shot.transform.forward, new Vector3(4f, 0f, 3f)), Is.LessThan(0.5f));
                Assert.AreEqual(new Vector3(0f, 0f, 0f), shadow.transform.localPosition);
                Assert.That(Vector3.Angle(shadow.transform.forward, new Vector3(4f, 0f, 3f)), Is.LessThan(0.5f));
            } finally {
                Object.DestroyImmediate(shot);
                Object.DestroyImmediate(shadow);
            }
        }
    }
}
