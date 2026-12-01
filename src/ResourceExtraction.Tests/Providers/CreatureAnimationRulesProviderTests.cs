namespace ResourceExtraction.Tests.Providers;

using System.IO;
using GameData.Resources.Animation;
using ResourceExtraction.Providers;
using Xunit;

/// <summary>The creature animation rules are served as CREATANI.DAT though no archive has them (TASK-1166).</summary>
public class CreatureAnimationRulesProviderTests {
    [SkippableFact]
    public void TheProviderServesTheShippedRules() {
        string? dir = System.AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir) && !File.Exists(Path.Combine(dir, "OriginalGame", "KRONDOR.001"))) {
            dir = Path.GetDirectoryName(dir);
        }
        Skip.If(string.IsNullOrEmpty(dir), "OriginalGame/KRONDOR.001 not found");
        var provider = new GeneralResourceProvider(Path.Combine(dir!, "OriginalGame"));

        Assert.True(provider.CanProvideResource("creatani.dat"));
        CreatureAnimationRules rules = provider.GetResource<CreatureAnimationRules>(CreatureAnimationRules.ResourceId);

        Assert.Equal(CreatureAnimationRules.ResourceId, rules.Id);
        Assert.Equal(240, rules.Animations[CreatureAnimationKind.Swing].Duration.Ms);
    }
}
