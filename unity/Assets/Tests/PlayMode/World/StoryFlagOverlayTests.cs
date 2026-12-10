namespace BakAgain.Tests.PlayMode.World {
    using BakAgain.Core;
    using NUnit.Framework;

    /// <summary>
    /// The session keeps no story flag the save cannot hold, so a flag reads the same before a save and
    /// after the reload (StoryFlagSaveOracle, law 3; owner's decision 2026-12-10).
    /// </summary>
    public class StoryFlagOverlayTests {
        [TestCase(56000)]   // high band, bit -1: the original's write shifts out
        [TestCase(56009)]   // high band, bit 8: truncated
        [TestCase(56501)]   // row 50, past the 50-byte block
        [TestCase(8500)]    // past the low band: the original never stores it
        public void AFlagWithNoSavedBitIsNotKept(int id) {
            var session = new GameSession();
            session.SetGlobalValue(id, 1);
            Assert.That(session.GetGlobalValue(id) ?? 0, Is.EqualTo(0));
        }

        [TestCase(56013)]
        [TestCase(8127)]
        public void AFlagWithASavedBitIsKept(int id) {
            var session = new GameSession();
            session.SetGlobalValue(id, 1);
            Assert.That(session.GetGlobalValue(id), Is.EqualTo(1));
        }
    }
}
