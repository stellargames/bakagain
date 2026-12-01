namespace BakAgain.Tests.Editor.Combat {
    using BakAgain.World.Encounters;
    using GameData.Resources.Animation;
    using GameData.Resources.Combat;
    using GameData.Resources.World;
    using NUnit.Framework;

    /// <summary>Pins today's Unity-side animation rules against the engine-free resolver (TASK-1166).</summary>
    public class CreatureAnimationEquivalenceTests {
        private static readonly CreatureAnimationRules Rules = CreatureAnimationRules.CreateShipped();

        private static readonly (int Slot, CreatureAnimationKind Kind)[] Attacks = {
            (CombatAnimSlot.Swing, CreatureAnimationKind.Swing),
            (CombatAnimSlot.Thrust, CreatureAnimationKind.Thrust),
            (CombatAnimSlot.Crossbow, CreatureAnimationKind.Crossbow),
            (CombatAnimSlot.Windup, CreatureAnimationKind.Windup),
            (CombatAnimSlot.CastSwing, CreatureAnimationKind.Cast),
        };

        [Test]
        public void EveryAttackRunEqualsAttackSwingForEveryOctant() {
            foreach ((int slot, CreatureAnimationKind kind) in Attacks) {
                for (int octant = -1; octant <= 7; octant++) {
                    OriginalRun run = CreatureAnimationResolver.RunFor(Rules, kind, octant);
                    (int start, int frames) = AttackSwing.RunFor(slot, octant);
                    Assert.AreEqual((start, frames), (run.Start, run.Frames), $"{kind} octant {octant} run");
                    Assert.AreEqual(AttackSwing.FlipsFor(slot, octant), run.Mirrored, $"{kind} octant {octant} flip");
                }
            }
        }

        [Test]
        public void TheSwingStartMatchesRunStartFor() {
            for (int octant = -1; octant <= 7; octant++) {
                Assert.AreEqual(AttackSwing.RunStartFor(octant),
                    CreatureAnimationResolver.RunFor(Rules, CreatureAnimationKind.Swing, octant).Start, $"octant {octant}");
            }
        }

        /// <summary>The body's frame is a BITMAP index (corpse.CollapseLastFrame = face.BitmapIndex); the resolver
        /// counts POSITIONS in the slot-1 mesh. They differ by the mesh's first bitmap (15 on a mordel), so the
        /// run is mapped by adding that base; the body's position is EncounterActorPose.SpriteColumn(DownedKind).</summary>
        [TestCase(0)]
        [TestCase(15)]
        public void TheDeathRunEndsOnTheBodysFrame(int bitmapBase) {
            for (int octant = 0; octant < 8; octant++) {
                OriginalRun run = CreatureAnimationResolver.RunFor(Rules, CreatureAnimationKind.Death, octant);
                int column = EncounterActorPose.SpriteColumn(EncounterActorPose.DownedKind, octant, out bool mirrored);
                int[] expected = new int[run.Frames];
                for (int i = 0; i < run.Frames; i++) {
                    expected[i] = bitmapBase + run.Start + i;
                }
                CollectionAssert.AreEqual(expected, DeathCollapse.FramesFor(bitmapBase + column), $"octant {octant}");
                Assert.AreEqual(mirrored, run.Mirrored, $"octant {octant} mirror");
            }
        }

        [Test]
        public void AttackAndDeathDelaysAreFourTicks() {
            Assert.AreEqual(AttackSwing.FrameDelayTicks, CreatureAnimationResolver.MsToTicks(240));
            Assert.AreEqual(DeathCollapse.FrameDelayTicks, CreatureAnimationResolver.MsToTicks(240));
        }
    }
}
