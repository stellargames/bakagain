namespace BetrayalAtKrondor.Tests.Animation;

using GameData.Resources.Animation;
using Xunit;

/// <summary>The frames under a clip share its length, counted from its start.</summary>
public class ClipTimingTests {
    [Fact]
    public void AFrameLastsItsShare() => Assert.Equal(0.125, ClipTiming.FrameSeconds(10.0, 0.5, 1, 4, 10.0), 6);

    [Fact]
    public void AFrameThatStartedLateIsShorter() => Assert.Equal(0.1, ClipTiming.FrameSeconds(10.0, 0.5, 2, 4, 10.15), 6);

    [Fact]
    public void DelaysDoNotAddUp() {
        double now = 10.0;
        for (var frame = 1; frame <= 4; frame++) {
            now += 0.02;
            now += ClipTiming.FrameSeconds(10.0, 0.5, frame, 4, now);
        }
        Assert.Equal(10.5, now, 6);
    }

    [Fact]
    public void AfterALongDelayTheFramesCatchUp() => Assert.Equal(0, ClipTiming.FrameSeconds(10.0, 0.5, 3, 4, 11.0));
}
