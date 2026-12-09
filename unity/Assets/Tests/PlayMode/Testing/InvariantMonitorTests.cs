namespace BakAgain.Tests.PlayMode.Testing {
    using System.Collections.Generic;
    using BakAgain.Testing;
    using NUnit.Framework;

    /// <summary>The live invariant monitor's rules and episodes (TASK-1237).</summary>
    public class InvariantMonitorTests {
        private static InvariantMonitor.Snapshot Travel(int track = 5, int zoneTrack = 5) => new() {
            InWorld = true, TravelIsTop = true, CurrentTrack = track, ZoneTrack = zoneTrack,
        };

        private static List<string> Run(InvariantMonitor.Rule[] rules, InvariantMonitor.Snapshot s, float now) =>
            InvariantMonitor.Evaluate(rules, s, now);

        [Test]
        public void ACombatScreenWithNoFightIsReportedOnceAfterItsGrace() {
            var rules = InvariantMonitor.Rules();
            var stuck = new InvariantMonitor.Snapshot { InWorld = true, CombatScreenUp = true };

            Assert.That(Run(rules, stuck, 0f), Is.Empty, "a transition may pass through it");
            Assert.That(Run(rules, stuck, 2f), Is.Empty);
            List<string> reported = Run(rules, stuck, 3.5f);
            Assert.That(reported, Has.Count.EqualTo(1));
            StringAssert.Contains("combat screen", reported[0]);
            Assert.That(Run(rules, stuck, 10f), Is.Empty, "one report per episode");
        }

        [Test]
        public void TheCombatScreenDuringAFightOrUnderTheOutcomeLineIsFine() {
            var rules = InvariantMonitor.Rules();
            Assert.That(Run(rules, new InvariantMonitor.Snapshot { InWorld = true, CombatScreenUp = true, FightInProgress = true }, 0f), Is.Empty);
            Assert.That(Run(rules, new InvariantMonitor.Snapshot { InWorld = true, CombatScreenUp = true, FightInProgress = true }, 60f), Is.Empty);
            Assert.That(Run(rules, new InvariantMonitor.Snapshot { InWorld = true, CombatScreenUp = true, ArenaShown = true }, 120f), Is.Empty);
        }

        [Test]
        public void AnEpisodeThatEndsAndComesBackIsReportedAgain() {
            var rules = InvariantMonitor.Rules();
            var stuck = new InvariantMonitor.Snapshot { InWorld = true, CombatScreenUp = true };
            Run(rules, stuck, 0f);
            Assert.That(Run(rules, stuck, 4f), Has.Count.EqualTo(1));
            Assert.That(Run(rules, new InvariantMonitor.Snapshot { InWorld = true }, 5f), Is.Empty);
            Run(rules, stuck, 6f);
            Assert.That(Run(rules, stuck, 10f), Has.Count.EqualTo(1));
        }

        [Test]
        public void IdleTravelMustEndOnTheZonesTrack() {
            var rules = InvariantMonitor.Rules();
            Assert.That(Run(rules, Travel(track: 1002, zoneTrack: -1), 0f), Is.Empty);
            List<string> reported = Run(rules, Travel(track: 1002, zoneTrack: -1), 20f);
            Assert.That(reported, Has.Count.EqualTo(1));
            StringAssert.Contains("1002", reported[0]);

            var fresh = InvariantMonitor.Rules();
            Run(fresh, Travel(), 0f);
            Assert.That(Run(fresh, Travel(), 60f), Is.Empty, "the zone's own track");
            var lingering = Travel(track: 1002, zoneTrack: -1);
            lingering.MusicLingering = true;
            Run(fresh, lingering, 0f);
            Assert.That(Run(fresh, lingering, 60f), Is.Empty, "Enhanced lets a dialog's song play on");
            var dialogUp = Travel(track: 1002, zoneTrack: -1);
            dialogUp.TravelIsTop = false;
            Run(fresh, dialogUp, 0f);
            Assert.That(Run(fresh, dialogUp, 60f), Is.Empty, "something is open over travel");
        }

        [Test]
        public void ADialogCountedWithNoneOnScreenAndAnUnconsumedPassAreReported() {
            var rules = InvariantMonitor.Rules();
            var counted = new InvariantMonitor.Snapshot { InWorld = true, DialogsPlaying = 1 };
            Run(rules, counted, 0f);
            Assert.That(Run(rules, counted, 11f), Has.Count.EqualTo(1));
            var shown = counted;
            shown.DialogLayerUp = true;
            var fresh = InvariantMonitor.Rules();
            Run(fresh, shown, 0f);
            Assert.That(Run(fresh, shown, 60f), Is.Empty);

            var pass = Travel();
            pass.HotspotPassRequested = true;
            var again = InvariantMonitor.Rules();
            Run(again, pass, 0f);
            Assert.That(Run(again, pass, 4f), Has.Count.EqualTo(1));
        }

        [Test]
        public void NothingIsCheckedOutsideTheWorld() {
            var rules = InvariantMonitor.Rules();
            var menu = new InvariantMonitor.Snapshot { CombatScreenUp = true, DialogsPlaying = 3 };
            Run(rules, menu, 0f);
            Assert.That(Run(rules, menu, 100f), Is.Empty);
        }
    }
}
