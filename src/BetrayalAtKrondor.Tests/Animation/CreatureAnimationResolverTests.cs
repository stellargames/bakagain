namespace BetrayalAtKrondor.Tests.Animation;

using System;
using GameData.Resources.Animation;
using Xunit;

public class CreatureAnimationResolverTests {
    private static readonly CreatureAnimationRules Rules = CreatureAnimationRules.CreateShipped();

    /// <summary>The walking columns the port drew from a code table before TASK-1166, as literals: the
    /// table is gone (EncounterActorPose now asks the resolver), so comparing the two would be the
    /// resolver against itself.</summary>
    [Fact]
    public void TheWalkColumnIsTheOldWalkingTableForAllEightOctants() {
        int[] columns = { 0, 3, 6, 9, 12, 9, 6, 3 };
        for (int o = 0; o < 8; o++) {
            Assert.Equal(columns[o], CreatureAnimationResolver.WalkColumn(Rules, o, out bool mirrored));
            Assert.Equal(o >= 5, mirrored);
        }
    }

    [Fact]
    public void TheWalkColumnOutsideTheEightOctantsIsZeroUnmirrored() {
        foreach (int o in new[] { -1, 8, 99 }) {
            Assert.Equal(0, CreatureAnimationResolver.WalkColumn(Rules, o, out bool mirrored));
            Assert.False(mirrored);
        }
    }

    /// <summary>The idle re-roll the port computed as <c>(roll &amp; 7) + 8</c> before TASK-1166.</summary>
    [Fact]
    public void TheIdleRerollIsEightPlusTheLowThreeBitsForEveryRoll() {
        AnimationDuration idle = Rules.Animations[CreatureAnimationKind.Idle].Duration;
        for (int roll = -64; roll < 64; roll++) {
            Assert.Equal((roll & 7) + 8, CreatureAnimationResolver.FrameTicks(idle, roll, false));
        }
        Assert.Equal((int.MinValue & 7) + 8, CreatureAnimationResolver.FrameTicks(idle, int.MinValue, false));
        Assert.Equal((int.MaxValue & 7) + 8, CreatureAnimationResolver.FrameTicks(idle, int.MaxValue, false));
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
