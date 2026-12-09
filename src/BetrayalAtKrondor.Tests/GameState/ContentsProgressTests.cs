namespace BetrayalAtKrondor.Tests.GameState;

using GameData.Resources.GameState;
using Xunit;

/// <summary>The Contents screen's furthest chapter, <c>mainmenu_save_scan_highest_slot</c> (MAINMENU.C:1542).</summary>
public class ContentsProgressTests {
    [Fact]
    public void TheFurthestSaveUnlocksWithNoGameLoaded() =>
        Assert.Equal(5, ContentsProgress.HighestChapter(new[] { 2, 5, 3 }, finishedGame: false, playingChapter: 0));

    [Fact]
    public void NoSavesLeavesTheFirstChapter() =>
        Assert.Equal(1, ContentsProgress.HighestChapter(new int[0], finishedGame: false, playingChapter: 0));

    [Fact]
    public void AFinishedGameUnlocksPastChapterNine() =>
        Assert.Equal(10, ContentsProgress.HighestChapter(new[] { 3 }, finishedGame: true, playingChapter: 0));

    [Fact]
    public void TheChapterBeingPlayedRaisesItButNeverLowersIt() {
        Assert.Equal(6, ContentsProgress.HighestChapter(new[] { 4 }, finishedGame: false, playingChapter: 6));
        Assert.Equal(4, ContentsProgress.HighestChapter(new[] { 4 }, finishedGame: false, playingChapter: 2));
    }
}
