namespace BetrayalAtKrondor.Tests.Animation;

using System;
using System.Text.Json;
using GameData.Resources.Animation;
using Xunit;

public class CreatureAnimationRulesTests {
    [Fact]
    public void TheShippedFileHasTheSevenAnimations() =>
        Assert.Equal(Enum.GetValues(typeof(CreatureAnimationKind)).Length, CreatureAnimationRules.CreateShipped().Animations.Count);

    [Theory]
    [InlineData(CreatureAnimationKind.Idle, 0, 0, 3, FacingRule.Five)]
    [InlineData(CreatureAnimationKind.Death, 1, 0, 4, FacingRule.Three)]
    [InlineData(CreatureAnimationKind.Swing, 3, 1, 4, FacingRule.Three)]
    [InlineData(CreatureAnimationKind.Thrust, 4, 1, 2, FacingRule.Three)]
    [InlineData(CreatureAnimationKind.Crossbow, 7, 2, 4, FacingRule.Five)]
    [InlineData(CreatureAnimationKind.Windup, 8, 2, 2, FacingRule.Five)]
    [InlineData(CreatureAnimationKind.Cast, 9, 2, 2, FacingRule.Three)]
    public void EachRuleMatchesCactor(CreatureAnimationKind k, int slot, int bitmap, int perFacing, FacingRule f) {
        AnimationRule r = CreatureAnimationRules.CreateShipped().Animations[k];
        Assert.Equal(slot, r.Slot);
        Assert.Equal(bitmap, r.Bitmap);
        Assert.Equal(perFacing, r.FramesPerFacing);
        Assert.Equal(f, r.Facings);
    }

    [Fact]
    public void TheIdleWaits420ThenRerolls480To900() {
        AnimationRule r = CreatureAnimationRules.CreateShipped().Animations[CreatureAnimationKind.Idle];
        Assert.Equal(420, r.Duration.First);
        Assert.Equal(480, r.Duration.Min);
        Assert.Equal(900, r.Duration.Max);
        Assert.Equal(PlayDirection.PingPong, r.Direction);
    }

    [Fact]
    public void AttacksAndDeathLast240MsAFrame() {
        foreach (var (kind, r) in CreatureAnimationRules.CreateShipped().Animations) {
            if (kind == CreatureAnimationKind.Idle) {
                continue;
            }
            Assert.Equal(240, r.Duration.Ms);
            Assert.Equal(PlayDirection.Forward, r.Direction);
        }
    }

    [Fact]
    public void ADurationMayBeANumberOrAnObject() {
        var rules = CreatureAnimationRules.FromJson(
            "{\"Version\":1,\"Animations\":{\"Swing\":{\"Duration\":100},\"Idle\":{\"Duration\":{\"First\":1,\"Min\":2,\"Max\":3},\"Direction\":\"PingPong\"}}}");
        Assert.Equal(100, rules.Animations[CreatureAnimationKind.Swing].Duration.Ms);
        Assert.Equal(3, rules.Animations[CreatureAnimationKind.Idle].Duration.Max);
        string back = JsonSerializer.Serialize(rules);
        Assert.Contains("\"Duration\":100", back);
        var again = CreatureAnimationRules.FromJson(back);
        Assert.Equal(100, again.Animations[CreatureAnimationKind.Swing].Duration.Ms);
        Assert.Equal(1, again.Animations[CreatureAnimationKind.Idle].Duration.First);
        Assert.Equal(PlayDirection.PingPong, again.Animations[CreatureAnimationKind.Idle].Direction);
    }
}
