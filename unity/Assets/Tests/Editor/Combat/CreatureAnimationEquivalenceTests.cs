namespace BakAgain.Tests.Editor.Combat {
    using BakAgain.World.Encounters;
    using GameData.Resources.Animation;
    using GameData.Resources.Combat;
    using GameData.Resources.World;
    using NUnit.Framework;

    /// <summary>
    /// Pins the creature animation runs to what the port computed from code constants before TASK-1166.
    /// </summary>
    /// <remarks>
    /// Since TASK-1166 <see cref="AttackSwing"/> and <see cref="DeathCollapse"/> ask the resolver, so comparing
    /// them with it would be the resolver against itself. The expected values are therefore LITERALS, taken from
    /// the constant code before it was deleted (frame base the original's startCreatureBitmapAnimation @0x5ec23, per-slot shape), and
    /// both the consumer and the resolver are held to them.
    /// </remarks>
    public class CreatureAnimationEquivalenceTests {
        private static readonly CreatureAnimationRules Rules = CreatureAnimationRules.CreateShipped();

        // Per slot: frames per facing, then start and mirror for octants -1..7.
        private static readonly (int Slot, CreatureAnimationKind Kind, int Frames, int[] Starts, bool[] Flips)[] Attacks = {
            (CombatAnimSlot.Swing, CreatureAnimationKind.Swing, 4,
                new[] { 0, 0, 0, 4, 4, 8, 8, 4, 4 }, Flips(7)),
            (CombatAnimSlot.Thrust, CreatureAnimationKind.Thrust, 2,
                new[] { 0, 0, 0, 2, 2, 4, 4, 2, 2 }, Flips(7)),
            (CombatAnimSlot.Crossbow, CreatureAnimationKind.Crossbow, 4,
                new[] { 0, 0, 4, 8, 12, 16, 12, 8, 4 }, Flips(6)),
            (CombatAnimSlot.Windup, CreatureAnimationKind.Windup, 2,
                new[] { 0, 0, 2, 4, 6, 8, 6, 4, 2 }, Flips(6)),
            (CombatAnimSlot.CastSwing, CreatureAnimationKind.Cast, 2,
                new[] { 0, 0, 0, 2, 2, 4, 4, 2, 2 }, Flips(7)),
        };

        /// <summary>Mirrored from table index <paramref name="from"/> (octant from - 1) on.</summary>
        private static bool[] Flips(int from) {
            var f = new bool[9];
            for (int i = from; i < 9; i++) {
                f[i] = true;
            }
            return f;
        }

        [Test]
        public void EveryAttackRunIsThePortsForEveryOctant() {
            foreach ((int slot, CreatureAnimationKind kind, int frames, int[] starts, bool[] flips) in Attacks) {
                for (int octant = -1; octant <= 7; octant++) {
                    int i = octant + 1;
                    OriginalRun run = CreatureAnimationResolver.RunFor(Rules, kind, octant);
                    Assert.AreEqual((starts[i], frames), (run.Start, run.Frames), $"{kind} octant {octant} resolver run");
                    Assert.AreEqual(flips[i], run.Mirrored, $"{kind} octant {octant} resolver flip");
                    Assert.AreEqual((starts[i], frames), AttackSwing.RunFor(slot, octant), $"{kind} octant {octant} AttackSwing run");
                    Assert.AreEqual(flips[i], AttackSwing.FlipsFor(slot, octant), $"{kind} octant {octant} AttackSwing flip");
                }
            }
        }

        [Test]
        public void TheSwingStartIsZeroFourEight() {
            int[] starts = { 0, 0, 0, 4, 4, 8, 8, 4, 4 };
            for (int octant = -1; octant <= 7; octant++) {
                Assert.AreEqual(starts[octant + 1], AttackSwing.RunFor(AttackSwing.SwingSlot, octant).Start, $"octant {octant}");
            }
        }

        /// <summary>The body's frame is a BITMAP index (corpse.CollapseLastFrame = face.BitmapIndex); the resolver
        /// counts POSITIONS in the slot-1 mesh. They differ by the mesh's first bitmap (15 on a mordel), so the
        /// run is mapped by adding that base; the body's position is EncounterActorPose.SpriteColumn(DownedKind),
        /// whose { 3, 7, 11, 7 } stays a code table (spec: the world's downed pose).</summary>
        [TestCase(0)]
        [TestCase(15)]
        public void TheDeathRunEndsOnTheBodysFrame(int bitmapBase) {
            for (int octant = 0; octant < 8; octant++) {
                OriginalRun run = CreatureAnimationResolver.RunFor(Rules, CreatureAnimationKind.Death, octant);
                int column = EncounterActorPose.SpriteColumn(Rules, EncounterActorPose.DownedKind, octant, out bool mirrored);
                int[] expected = new int[4];
                for (int i = 0; i < 4; i++) {
                    expected[i] = bitmapBase + column - 3 + i;
                    Assert.AreEqual(bitmapBase + run.Start + i, expected[i], $"octant {octant} resolver frame {i}");
                }
                Assert.AreEqual(4, run.Frames, $"octant {octant}");
                CollectionAssert.AreEqual(expected, DeathCollapse.FramesFor(bitmapBase + column), $"octant {octant}");
                Assert.AreEqual(mirrored, run.Mirrored, $"octant {octant} mirror");
            }
        }

        [Test]
        public void AttackAndDeathDelaysAreFourTicks() {
            Assert.AreEqual(4, CreatureAnimationResolver.FrameTicks(Rules.Animations[CreatureAnimationKind.Swing].Duration, 0, first: false));
            Assert.AreEqual(4, CreatureAnimationResolver.FrameTicks(Rules.Animations[CreatureAnimationKind.Death].Duration, 0, first: false));
            Assert.AreEqual(4, Rules.Animations[CreatureAnimationKind.Swing].FramesPerFacing);
            Assert.AreEqual(2, Rules.Animations[CreatureAnimationKind.Thrust].FramesPerFacing);
            Assert.AreEqual(4, DeathCollapse.Frames);
        }

        /// <summary>The idle's first step and its re-roll, as the port had them: 7, then (roll &amp; 7) + 8.</summary>
        [Test]
        public void TheIdleDelaysAreSevenThenEightToFifteen() {
            Assert.AreEqual(7, CreatureAnimationStep.FirstGaitDelay(Rules, () => throw new AssertionException("the shipped First draws no roll")));
            for (int roll = -16; roll < 64; roll++) {
                Assert.AreEqual((roll & 7) + 8, CreatureAnimationStep.NextGaitDelay(Rules, roll), $"roll {roll}");
            }
        }
    }
}
