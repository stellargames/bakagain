namespace BakAgain.Tests.PlayMode.World {
    using BakAgain.World.Encounters;
    using NUnit.Framework;
    using UnityEngine;

    /// <summary>
    /// One spell that kills several plays their falls one after another: each death blocks until its
    /// four frames have played (handleActorDeath @0x5f5f6; the original's combat_actor_play_anim_sprite1 @0x5ef0c and startCreatureBitmapAnimation @0x5ec23). The port started every
    /// fall on the same redraw (TASK-1125 #2).
    /// </summary>
    public class FallsPlayInTurnTests {
        [Test]
        public void EachFallWaitsForTheOneBeforeIt() {
            var a = new GameObject("first").AddComponent<DeathCollapse>();
            var b = new GameObject("second").AddComponent<DeathCollapse>();
            try {
                DeathCollapse.EnterLine(a);
                DeathCollapse.EnterLine(b);
                Assert.IsTrue(DeathCollapse.IsFirstInLine(a));
                Assert.IsFalse(DeathCollapse.IsFirstInLine(b), "the second waits");

                DeathCollapse.LeaveLine(a);
                Assert.IsTrue(DeathCollapse.IsFirstInLine(b), "and goes once the first has fallen");
            } finally {
                DeathCollapse.LeaveLine(a);
                DeathCollapse.LeaveLine(b);
                Object.DestroyImmediate(a.gameObject);
                Object.DestroyImmediate(b.gameObject);
            }
        }

        [Test]
        public void ABodyBehindAnotherWaitsForItsNumber() {
            // The original kills one at a time, so the second body's number is not up until the first has
            // fallen (handleActorDeath @0x5f5f6; TASK-1232): a Flamecast target's 15 floated before the splash victim fell.
            var a = new GameObject("first").AddComponent<DeathCollapse>();
            var b = new GameObject("second").AddComponent<DeathCollapse>();
            System.Action was = DeathCollapse.LineMoved;
            int moved = 0;
            DeathCollapse.LineMoved = () => moved++;
            try {
                DeathCollapse.EnterLine(a);
                DeathCollapse.EnterLine(b);
                Assert.IsFalse(DeathCollapse.WaitsBehindAnother(a), "the first's number is up");
                Assert.IsTrue(DeathCollapse.WaitsBehindAnother(b), "the second's waits");

                DeathCollapse.LeaveLine(a);
                Assert.AreEqual(1, moved, "the line moving is told");
                Assert.IsFalse(DeathCollapse.WaitsBehindAnother(b), "and the second's number is up");
            } finally {
                DeathCollapse.LineMoved = was;
                DeathCollapse.LeaveLine(a);
                DeathCollapse.LeaveLine(b);
                Object.DestroyImmediate(a.gameObject);
                Object.DestroyImmediate(b.gameObject);
            }
        }

        [Test]
        public void AFallKeepsTheArenaBusyButDoesNotHoldARecoil() {
            // The death run renders every frame and that render ticks the recoil (playCreatureAnimationToCompletion @0x5ebfe,
            // the original's RenderWorldView @0x22069): a splash victim's tint held through both falls of a Flamecast (TASK-1232).
            var world = (BakAgain.World.WorldRuntime)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(BakAgain.World.WorldRuntime));
            System.Reflection.PropertyInfo playing = typeof(DeathCollapse).GetProperty(nameof(DeathCollapse.Playing));
            int was = DeathCollapse.Playing;
            try {
                Assert.IsFalse(world.RecoilHeldForTest, "the control: an idle arena");
                playing.SetValue(null, was + 1);
                Assert.IsTrue(world.ArenaBusyForTest, "a fall keeps the arena busy");
                Assert.IsFalse(world.RecoilHeldForTest, "but the recoil runs out while it plays");
            } finally {
                playing.SetValue(null, was);
            }
        }

        [Test]
        public void AFallWhoseBodyIsGoneDoesNotHoldTheLine() {
            var a = new GameObject("cleared").AddComponent<DeathCollapse>();
            var b = new GameObject("next").AddComponent<DeathCollapse>();
            try {
                DeathCollapse.EnterLine(a);
                DeathCollapse.EnterLine(b);
                Object.DestroyImmediate(a.gameObject);

                Assert.IsTrue(DeathCollapse.IsFirstInLine(b), "a redraw that cleared the arena frees the line");
            } finally {
                DeathCollapse.LeaveLine(b);
                Object.DestroyImmediate(b.gameObject);
            }
        }
    }
}
