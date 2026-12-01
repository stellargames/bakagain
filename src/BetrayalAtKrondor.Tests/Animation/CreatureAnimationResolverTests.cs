namespace BetrayalAtKrondor.Tests.Animation;

using System;
using GameData.Resources.Animation;
using GameData.Resources.Combat;
using GameData.Resources.World;
using Xunit;

public class CreatureAnimationResolverTests {
    private static readonly CreatureAnimationRules Rules = CreatureAnimationRules.CreateShipped();

    [Fact]
    public void TheWalkColumnIsEncounterActorPosesForAllEightOctants() {
        for (int o = 0; o < 8; o++) {
            int col = CreatureAnimationResolver.WalkColumn(Rules, o, out bool mirrored);
            Assert.Equal(EncounterActorPose.SpriteColumn(EncounterActorPose.WalkingKind, o, out bool m), col);
            Assert.Equal(m, mirrored);
        }
    }

    [Fact]
    public void TheWalkColumnOutsideTheEightOctantsIsZeroUnmirrored() {
        foreach (int o in new[] { -1, 8, 99 }) {
            Assert.Equal(EncounterActorPose.SpriteColumn(EncounterActorPose.WalkingKind, o, out bool m),
                CreatureAnimationResolver.WalkColumn(Rules, o, out bool mirrored));
            Assert.Equal(m, mirrored);
        }
    }

    [Fact]
    public void TheIdleRerollMatchesCreatureAnimationStepForEveryRoll() {
        AnimationDuration idle = Rules.Animations[CreatureAnimationKind.Idle].Duration;
        for (int roll = -64; roll < 64; roll++) {
            Assert.Equal(CreatureAnimationStep.NextGaitDelay(roll), CreatureAnimationResolver.FrameTicks(idle, roll, false));
        }
        Assert.Equal(CreatureAnimationStep.NextGaitDelay(int.MinValue), CreatureAnimationResolver.FrameTicks(idle, int.MinValue, false));
        Assert.Equal(CreatureAnimationStep.NextGaitDelay(int.MaxValue), CreatureAnimationResolver.FrameTicks(idle, int.MaxValue, false));
    }

    [Fact]
    public void TheIdlesFirstStepIsSeven() =>
        Assert.Equal(7, CreatureAnimationResolver.FrameTicks(Rules.Animations[CreatureAnimationKind.Idle].Duration, 0, first: true));

    [Fact]
    public void AFixedDurationIgnoresTheRollAndFirst() =>
        Assert.Equal(4, CreatureAnimationResolver.FrameTicks(Rules.Animations[CreatureAnimationKind.Swing].Duration, 5, first: true));

    [Theory]
    [InlineData(240, 4)]
    [InlineData(450, 8)]
    [InlineData(10, 1)]
    [InlineData(60, 1)]
    public void MsRoundToTheNearestArenaFrameNeverBelowOne(int ms, int ticks) =>
        Assert.Equal(ticks, CreatureAnimationResolver.MsToTicks(ms));

    [Fact]
    public void SwingRunsAreZeroFourEightAndMirrorAboveFour() {
        int[] starts = { 0, 0, 4, 4, 8, 8, 4, 4 };
        for (int o = 0; o < 8; o++) {
            OriginalRun run = CreatureAnimationResolver.RunFor(Rules, CreatureAnimationKind.Swing, o);
            Assert.Equal(starts[o], run.Start);
            Assert.Equal(4, run.Frames);
            Assert.Equal(o >= 6, run.Mirrored); // the octant is made even first (5 -> 4), per the original
        }
    }

    [Fact]
    public void ThreeFacingMirrorFollowsTheEvenedOctant() {
        // octant 5 evens to 4: not mirrored; octant 6 and 7 even to 6: mirrored.
        Assert.False(CreatureAnimationResolver.RunFor(Rules, CreatureAnimationKind.Swing, 5).Mirrored);
        Assert.True(CreatureAnimationResolver.RunFor(Rules, CreatureAnimationKind.Swing, 6).Mirrored);
        Assert.True(CreatureAnimationResolver.RunFor(Rules, CreatureAnimationKind.Swing, 7).Mirrored);
    }

    [Fact]
    public void ThrustRunsAreHalfAsLong() {
        int[] starts = { 0, 0, 2, 2, 4, 4, 2, 2 };
        for (int o = 0; o < 8; o++) {
            OriginalRun run = CreatureAnimationResolver.RunFor(Rules, CreatureAnimationKind.Thrust, o);
            Assert.Equal(starts[o], run.Start);
            Assert.Equal(2, run.Frames);
        }
    }

    [Fact]
    public void FiveFacingRunsUseTheFacingTimesFramesPerFacing() {
        int[] starts = { 0, 4, 8, 12, 16, 12, 8, 4 };
        for (int o = 0; o < 8; o++) {
            OriginalRun run = CreatureAnimationResolver.RunFor(Rules, CreatureAnimationKind.Crossbow, o);
            Assert.Equal(starts[o], run.Start);
            Assert.Equal(4, run.Frames);
            Assert.Equal(o >= 5, run.Mirrored);
        }
    }

    [Fact]
    public void AnUnknownOctantMinusOneIsTreatedAsZero() =>
        Assert.Equal(CreatureAnimationResolver.RunFor(Rules, CreatureAnimationKind.Swing, 0),
            CreatureAnimationResolver.RunFor(Rules, CreatureAnimationKind.Swing, -1));

    [Fact]
    public void AKindTheRulesLackIsRejected() {
        var empty = new CreatureAnimationRules();
        Assert.Throws<ArgumentException>(() => CreatureAnimationResolver.RunFor(empty, CreatureAnimationKind.Swing, 0));
    }
}
