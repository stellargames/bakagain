namespace BakAgain.Tests.Editor.Core {
    using BakAgain.Core;
    using NUnit.Framework;

    public class PerfLogTests {
        [Test]
        public void StatTicksSumsUserAndSystemTime() {
            const string stat = "4242 (HIDInput) S 1 4242 4242 0 -1 4194368 10 0 0 0 1234 567 0 0 20 0 30 0 100 0 0";
            Assert.AreEqual(1234 + 567, PerfLog.StatTicks(stat));
        }

        [Test]
        public void StatTicksSurvivesBracketsAndSpacesInTheName() {
            const string stat = "77 (Job) Worker (2)) R 1 77 77 0 -1 0 0 0 0 0 9 1 0 0 20 0 1 0 5 0 0";
            Assert.AreEqual(10, PerfLog.StatTicks(stat));
        }

        [Test]
        public void ThreadGroupFoldsNumberedWorkers() {
            Assert.AreEqual("Job.Worker", PerfLog.ThreadGroup("Job.Worker 12"));
            Assert.AreEqual(PerfLog.ThreadGroup("Job.Worker 3"), PerfLog.ThreadGroup("Job.Worker 12"));
            Assert.AreEqual("HIDInput", PerfLog.ThreadGroup("HIDInput"));
        }
    }
}
