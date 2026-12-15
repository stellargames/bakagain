namespace BakAgain.Tests.Editor.Combat {
    using BakAgain.World.Encounters;
    using NUnit.Framework;

    /// <summary>
    /// The death run shows the sprite's four death pictures and holds the last: sprite1 is four
    /// frames (combat_actor_play_anim_sprite1 @0x5ef0c) and a non-0 slot ends on end_frame and stays (advanceCreatureAnimationFrame @0x5d37a).
    /// The port played last-3..last-1 and left the body one picture short (TASK-1100 D7).
    /// </summary>
    public class DeathCollapseFramesTests {
        [Test]
        public void TheRunEndsOnTheLastPicture() {
            CollectionAssert.AreEqual(new[] { 17, 18, 19, 20 }, DeathCollapse.FramesFor(20));
        }
    }
}
