namespace BakAgain.Tests.Editor.ResourceManagement {
    using BakAgain.Combat;
    using BakAgain.ResourceManagement;
    using BakAgain.Tests.Editor.Core.Fixtures;
    using BakAgain.Tests.TestSupport;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using NUnit.Framework;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;
    using UnityEngine;
    using UnityEngine.ResourceManagement.ResourceLocations;

    /// <summary>
    /// The creature animation rules ship as <see cref="CreatureAnimationRules.ResourceId"/> (TASK-1166) and a
    /// mod changes them with <c>Overrides/DAT/CREATANI.json</c>, merged onto the shipped rules, so the document
    /// names only what it changes. Only timing may change: a shape field is reset with a warning, and a broken
    /// duration is reset to the shipped one. The real locator and the real provider step, as in
    /// <see cref="CombatAffinityOverrideTests"/>.
    /// </summary>
    [BakAgain.Tests.TestSupport.CheckExpectedLog]
    public class CreatureAnimationOverrideTests {
        private TempOverrideDirectory _overrides;

        [SetUp]
        public void BorrowTheOverrideDirectory() {
            _overrides = new TempOverrideDirectory();
            CreatureAnimations.Forget();
        }

        [TearDown]
        public void ReturnTheOverrideDirectory() {
            _overrides?.Dispose();
            _overrides = null;
            CreatureAnimations.Forget();
        }

        private CreatureAnimationRules LoadMod(string json) {
            _overrides.Write("DAT", "CREATANI.json", json);
            Assert.IsTrue(new OverrideResourceLocator().Locate(
                CreatureAnimationRules.ResourceId, typeof(CreatureAnimationRules), out IList<IResourceLocation> at),
                "CREATANI.DAT must resolve to Overrides/DAT/CREATANI.json");
            var merged = (CreatureAnimationRules)OverrideResourceProvider.LoadOverrideObject(
                at[0].InternalId, typeof(CreatureAnimationRules), CreatureAnimationRules.ResourceId);
            return CreatureAnimations.Validated(merged);
        }

        private static AnimationDuration DurationOf(CreatureAnimationRules rules, CreatureAnimationKind kind) =>
            rules.Animations[kind].Duration;

        private static string Show(AnimationDuration d) => $"{d.Ms}|{d.First}|{d.Min}|{d.Max}";

        private static List<string> Warnings(System.Action act) {
            var warnings = new List<string>();
            Application.LogCallback capture = (condition, _, type) => {
                if (type == LogType.Warning || type == LogType.Error) {
                    warnings.Add(condition);
                }
            };
            Application.logMessageReceived += capture;
            try {
                act();
            } finally {
                Application.logMessageReceived -= capture;
            }
            return warnings;
        }

        [Test]
        public void WithoutAModTheShippedRulesLoad() {
            var provider = new FakeResourceProviderService();
            provider.Register(CreatureAnimationRules.ResourceId, CreatureAnimationRules.CreateShipped());

            CreatureAnimations.LoadAsync(provider, this).GetAwaiter().GetResult();

            Assert.AreEqual(240, DurationOf(CreatureAnimations.Rules, CreatureAnimationKind.Swing).Ms);
            Assert.AreEqual(420, DurationOf(CreatureAnimations.Rules, CreatureAnimationKind.Idle).First);
        }

        [Test]
        public void ALoadThatFailsFallsBackToTheShippedRules() {
            ExpectedLog.Expect(LogType.Warning, new Regex("CREATANI.DAT.*shipped"));
            var provider = new FakeResourceProviderService();
            provider.RegisterFailure(CreatureAnimationRules.ResourceId, new System.InvalidOperationException("boom"));

            CreatureAnimations.LoadAsync(provider, this).GetAwaiter().GetResult();

            Assert.AreEqual(240, DurationOf(CreatureAnimations.Rules, CreatureAnimationKind.Swing).Ms);
        }

        [Test]
        public void AModDocumentSlowsEverySwing() {
            CreatureAnimationRules rules = null;
            List<string> warnings = Warnings(() => rules = LoadMod("{\"Animations\":{\"Swing\":{\"Duration\":480}}}"));

            Assert.AreEqual(480, DurationOf(rules, CreatureAnimationKind.Swing).Ms);
            AnimationDuration idle = DurationOf(rules, CreatureAnimationKind.Idle);
            Assert.AreEqual("|420|480|900", Show(idle), "the idle is untouched");
            Assert.AreEqual(4, rules.Animations[CreatureAnimationKind.Swing].FramesPerFacing, "the shape is kept");
            CollectionAssert.IsEmpty(warnings, "a timing change is legitimate and silent");
        }

        /// <summary>Dictionary keys survive the Newtonsoft merge as names: a partial idle document lands on the idle.</summary>
        [Test]
        public void APartialDurationMergesOntoTheRightAnimation() {
            CreatureAnimationRules rules = null;
            List<string> warnings = Warnings(() => rules = LoadMod("{\"Animations\":{\"Idle\":{\"Duration\":{\"Max\":1200}}}}"));

            AnimationDuration idle = DurationOf(rules, CreatureAnimationKind.Idle);
            Assert.AreEqual("|420|480|1200", Show(idle));
            Assert.AreEqual(PlayDirection.PingPong, rules.Animations[CreatureAnimationKind.Idle].Direction);
            Assert.AreEqual(240, DurationOf(rules, CreatureAnimationKind.Swing).Ms, "no other animation moved");
            CollectionAssert.IsEmpty(warnings);
        }

        [Test]
        public void AFixedDurationCanBecomeARandomOne() {
            CreatureAnimationRules rules = null;
            List<string> warnings = Warnings(() => rules = LoadMod(
                "{\"Animations\":{\"Swing\":{\"Duration\":{\"Min\":180,\"Max\":300},\"Direction\":\"PingPong\"}}}"));

            AnimationDuration swing = DurationOf(rules, CreatureAnimationKind.Swing);
            Assert.AreEqual("||180|300", Show(swing), "the object replaces the shipped number");
            Assert.AreEqual(PlayDirection.PingPong, rules.Animations[CreatureAnimationKind.Swing].Direction);
            CollectionAssert.IsEmpty(warnings);
        }

        /// <summary>{"Ms": n} on a re-rolled duration REPLACES it with a fixed one, like a bare number: merged into the
        /// shipped {First, Min, Max} it was Ms beside Min/Max, which is invalid, and the mod was reset.</summary>
        [TestCase("{\"Animations\":{\"Idle\":{\"Duration\":{\"Ms\":300}}}}")]
        [TestCase("{\"Animations\":{\"Idle\":{\"Duration\":{\"ms\":300}}}}")]
        public void AnMsObjectOnARandomDurationReplacesIt(string json) {
            CreatureAnimationRules rules = null;
            List<string> warnings = Warnings(() => rules = LoadMod(json));

            Assert.AreEqual("300|||", Show(DurationOf(rules, CreatureAnimationKind.Idle)));
            CollectionAssert.IsEmpty(warnings);
        }

        [Test]
        public void AModCannotChangeTheShapeOfARun() {
            ExpectedLog.Expect(LogType.Warning, new Regex("Swing.*FramesPerFacing"));

            CreatureAnimationRules rules = LoadMod("{\"Animations\":{\"Swing\":{\"FramesPerFacing\":7,\"Duration\":300}}}");

            Assert.AreEqual(4, rules.Animations[CreatureAnimationKind.Swing].FramesPerFacing);
            Assert.AreEqual(300, DurationOf(rules, CreatureAnimationKind.Swing).Ms, "the timing in the same entry is kept");
        }

        [Test]
        public void EveryShapeFieldIsResetWithItsOwnWarning() {
            ExpectedLog.Expect(LogType.Warning, new Regex("Cast.*Slot"));
            ExpectedLog.Expect(LogType.Warning, new Regex("Cast.*Bitmap"));
            ExpectedLog.Expect(LogType.Warning, new Regex("Cast.*Facings"));

            CreatureAnimationRules rules = LoadMod("{\"Animations\":{\"Cast\":{\"Slot\":2,\"Bitmap\":0,\"Facings\":\"Five\"}}}");

            AnimationRule cast = rules.Animations[CreatureAnimationKind.Cast];
            Assert.AreEqual("9 2 Three", $"{cast.Slot} {cast.Bitmap} {cast.Facings}");
        }

        /// <summary>A partial object on a fixed duration is Min without Max: reset to the shipped 240.</summary>
        [Test]
        public void APartialDurationObjectOnAFixedDurationIsReset() {
            ExpectedLog.Expect(LogType.Warning, new Regex("Thrust.*Duration"));

            CreatureAnimationRules rules = LoadMod("{\"Animations\":{\"Thrust\":{\"Duration\":{\"Min\":300}}}}");

            AnimationDuration thrust = DurationOf(rules, CreatureAnimationKind.Thrust);
            Assert.AreEqual("240|||", Show(thrust));
        }

        [TestCase("{\"Animations\":{\"Death\":{\"Duration\":0}}}", CreatureAnimationKind.Death)]
        [TestCase("{\"Animations\":{\"Death\":{\"Duration\":-60}}}", CreatureAnimationKind.Death)]
        [TestCase("{\"Animations\":{\"Idle\":{\"Duration\":{\"Min\":-1}}}}", CreatureAnimationKind.Idle)]
        [TestCase("{\"Animations\":{\"Idle\":{\"Duration\":{\"First\":0}}}}", CreatureAnimationKind.Idle)]
        [TestCase("{\"Animations\":{\"Idle\":{\"Duration\":{\"Min\":1000}}}}", CreatureAnimationKind.Idle)]
        public void ABrokenDurationIsResetToTheShippedOne(string json, CreatureAnimationKind kind) {
            ExpectedLog.Expect(LogType.Warning, new Regex(kind + ".*Duration"));

            CreatureAnimationRules rules = LoadMod(json);

            AnimationDuration shipped = CreatureAnimationRules.CreateShipped().Animations[kind].Duration;
            AnimationDuration d = DurationOf(rules, kind);
            Assert.AreEqual(Show(shipped), Show(d));
        }

        [Test]
        public void ADocumentThatDoesNotParseLeavesTheShippedRules() {
            ExpectedLog.Expect(LogType.Error, new Regex("CREATANI.json skipped"));

            CreatureAnimationRules rules = LoadMod("{\"Animations\": {\"Swing\": ");

            Assert.AreEqual(240, DurationOf(rules, CreatureAnimationKind.Swing).Ms);
        }

        /// <summary>Reading the rules before the first load must not pin the shipped ones over a mod's.</summary>
        [Test]
        public void ReadingTheRulesEarlyDoesNotHideAMod() {
            Assert.AreEqual(240, DurationOf(CreatureAnimations.Rules, CreatureAnimationKind.Swing).Ms);
            var provider = new FakeResourceProviderService();
            var modded = CreatureAnimationRules.CreateShipped();
            modded.Animations[CreatureAnimationKind.Swing].Duration = new AnimationDuration { Ms = 480 };
            provider.Register(CreatureAnimationRules.ResourceId, modded);

            CreatureAnimations.LoadAsync(provider, this).GetAwaiter().GetResult();

            Assert.AreEqual(480, DurationOf(CreatureAnimations.Rules, CreatureAnimationKind.Swing).Ms);
        }

        [Test]
        public void ResettingTheModsLoadsTheRulesAgain() {
            var provider = new FakeResourceProviderService();
            provider.Register(CreatureAnimationRules.ResourceId, CreatureAnimationRules.CreateShipped());
            CreatureAnimations.LoadAsync(provider, this).GetAwaiter().GetResult();

            string modsRoot = ModLayers.ModsRootOverride;
            ModLayers.Reset();
            ModLayers.ModsRootOverride = modsRoot; // keep the borrowed scope's folder
            var modded = CreatureAnimationRules.CreateShipped();
            modded.Animations[CreatureAnimationKind.Swing].Duration = new AnimationDuration { Ms = 480 };
            provider.Register(CreatureAnimationRules.ResourceId, modded);
            CreatureAnimations.LoadAsync(provider, this).GetAwaiter().GetResult();

            Assert.AreEqual(480, DurationOf(CreatureAnimations.Rules, CreatureAnimationKind.Swing).Ms);
        }

        [Test]
        public void ALowercaseNameMergesOntoTheShippedAnimation() {
            ExpectedLog.Expect(LogType.Warning, new Regex("'swing' is read as 'Swing'"));
            ExpectedLog.Expect(LogType.Warning, new Regex("'idle' is read as 'Idle'"));

            CreatureAnimationRules rules = LoadMod(
                "{\"Animations\":{\"swing\":{\"Duration\":480},\"idle\":{\"Duration\":{\"Max\":1200}}}}");

            AnimationRule swing = rules.Animations[CreatureAnimationKind.Swing];
            Assert.AreEqual("480|||", Show(swing.Duration));
            Assert.AreEqual("3 1 4 Three Forward",
                $"{swing.Slot} {swing.Bitmap} {swing.FramesPerFacing} {swing.Facings} {swing.Direction}", "only the timing moved");
            AnimationRule idle = rules.Animations[CreatureAnimationKind.Idle];
            Assert.AreEqual("|420|480|1200", Show(idle.Duration));
            Assert.AreEqual(PlayDirection.PingPong, idle.Direction);
        }

        [Test]
        public void AnUnknownAnimationIsIgnoredWithOneWarning() {
            ExpectedLog.Expect(LogType.Warning, new Regex("'Fly' is not a creature animation"));

            CreatureAnimationRules rules = LoadMod(
                "{\"Animations\":{\"Fly\":{\"Duration\":480},\"Swing\":{\"Duration\":300}}}");

            Assert.AreEqual(300, DurationOf(rules, CreatureAnimationKind.Swing).Ms, "the rest of the document still applies");
            Assert.AreEqual(CreatureAnimationRules.CreateShipped().Animations.Count, rules.Animations.Count);
        }

        [Test]
        public void AMissingAnimationIsRestored() {
            ExpectedLog.Expect(LogType.Warning, new Regex("Cast.*missing"));
            CreatureAnimationRules rules = CreatureAnimationRules.CreateShipped();
            rules.Animations.Remove(CreatureAnimationKind.Cast);

            rules = CreatureAnimations.Validated(rules);

            Assert.AreEqual(9, rules.Animations[CreatureAnimationKind.Cast].Slot);
        }
    }
}
