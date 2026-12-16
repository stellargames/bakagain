namespace BakAgain.Tests.Editor.Core {
    using BakAgain.Core;
    using BakAgain.Tests.TestSupport;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;

    [CheckExpectedLog]
    public class TelemetryTests {
        [Test]
        public void PathIsTheArgumentAfterTheFlag() {
            Assert.AreEqual("/tmp/t.json", Telemetry.PathFrom(new[] { "bak", "-bak-telemetry", "/tmp/t.json" }));
            Assert.IsNull(Telemetry.PathFrom(new[] { "bak", "-bak-telemetry" }));
            Assert.IsNull(Telemetry.PathFrom(new[] { "bak", "-bak-telemetry", "-bak-perflog" }));
            Assert.IsNull(Telemetry.PathFrom(new[] { "bak" }));
        }

        [Test]
        public void AFailedWriteIsTriedAgain() {
            var session = new GameSession();
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "telemetry-" + System.Guid.NewGuid());
            string path = System.IO.Path.Combine(dir, "t.json");
            var writer = new Telemetry.Writer(path);
            try {
                ExpectedLog.Expect(UnityEngine.LogType.Warning, new System.Text.RegularExpressions.Regex("Telemetry: cannot write"));
                writer.Write(session);   // the directory does not exist yet
                System.IO.Directory.CreateDirectory(dir);
                writer.Write(session);
                Assert.IsTrue(System.IO.File.Exists(path), "the next tick writes once the file can be written");
            } finally {
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            }
        }

        [Test]
        public void SnapshotCarriesPositionChapterGoldAndSetFlags() {
            var s = new GameSession { CurrentZone = 3, PositionX = 1200, PositionY = 3400, PartyGold = 57 };
            s.SetChapter(2);
            s.SetGlobalFlag(17, true);
            s.SetGlobalFlag(18, false);

            JObject json = JObject.Parse(Telemetry.Snapshot(s));

            Assert.AreEqual(3, (int)json["zone"]);
            Assert.AreEqual(1200, (int)json["x"]);
            Assert.AreEqual(3400, (int)json["y"]);
            Assert.AreEqual(2, (int)json["chapter"]);
            Assert.AreEqual(57, (int)json["gold"]);
            CollectionAssert.Contains(json["flags"].ToObject<int[]>(), 17);
            CollectionAssert.DoesNotContain(json["flags"].ToObject<int[]>(), 18);
        }
    }
}
