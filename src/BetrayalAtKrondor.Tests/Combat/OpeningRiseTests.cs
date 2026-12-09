namespace BetrayalAtKrondor.Tests.Combat;

using GameData.Resources.Combat;
using Xunit;

public class OpeningRiseTests {
    [Fact]
    public void OnlyMakalasFightAndOnlyItsDreads() {
        Assert.True(OpeningRise.Applies(0x221));
        Assert.False(OpeningRise.Applies(0x220));
        Assert.True(OpeningRise.Rises(49));    // Dread
        Assert.False(OpeningRise.Rises(61));   // the Great One stands
    }

    [Fact]
    public void FiveHundredTicksAtFifteenAFrameIsThirtyFourFrames() {
        var rise = new OpeningRise();
        rise.Begin();
        Assert.Equal(GameData.Resources.World.WorldUp.FromOriginal(500), rise.Burial);
        var frames = 0;
        while (rise.AdvanceFrame()) {
            frames++;
        }
        Assert.Equal(33, frames);   // the 34th frame ends it: 501 ticks, the last one lapses the effect
        Assert.Equal(0, rise.Burial);
    }

    [Fact]
    public void NotBegunMeansNothingBuried() {
        var rise = new OpeningRise();
        Assert.False(rise.Running);
        Assert.Equal(0, rise.Burial);
    }
}
