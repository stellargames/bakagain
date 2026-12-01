namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;
    using BakAgain.Tests.TestSupport;
    using BakAgain.World.Encounters;
    using GameData.Resources.Animation;
    using GameData.Resources.Combat;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>
    /// One actor whose package cannot be timed (a tag naming a frame the sheet lacks) must not stop the idle of every
    /// other combatant: the animator walks all of them in one loop, and an exception there froze the whole arena
    /// (TASK-1166 final review). The reader now refuses such a package; this guards the loop itself.
    /// </summary>
    public class IdleSurvivesABadPackageTests {
        [UnityTest]
        public IEnumerator ABrokenPackageActorDoesNotFreezeTheOthers() {
            var arena = new GameObject("arena");
            try {
                var bad = new Combatant();
                var good = new Combatant { AnimDelay = 3 };
                var idle = arena.AddComponent<ArenaIdleAnimator>();
                idle.Bind((slot, party) => slot == 0 ? bad : good, n => 0);

                var broken = new CreaturePackage("BAD") {
                    Scale = 1,
                    Tags = new Dictionary<string, PackageTag> { ["idle_0"] = new PackageTag(0, 0, PlayDirection.Forward, null) },
                };
                var first = new GameObject("bad");
                first.transform.SetParent(arena.transform);
                first.AddComponent<ArenaCombatant>().RosterSlot = 0;
                first.AddComponent<DirectionalSprite>().UsePackage(broken, 0, 1);

                var second = new GameObject("good");
                second.transform.SetParent(arena.transform);
                second.AddComponent<ArenaCombatant>().RosterSlot = 1;
                second.AddComponent<DirectionalSprite>();

                ExpectedLog.Expect(LogType.Error, new Regex("idle.*BAD"));
                int before = good.AnimTick;
                float until = Time.realtimeSinceStartup + 1.5f;
                while (Time.realtimeSinceStartup < until) {
                    yield return null;
                }
                Assert.AreNotEqual(before, good.AnimTick, "the healthy combatant keeps breathing");
            } finally {
                Object.DestroyImmediate(arena);
            }
        }
    }
}
