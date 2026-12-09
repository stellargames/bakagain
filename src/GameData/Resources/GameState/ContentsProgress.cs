namespace GameData.Resources.GameState;

using System.Collections.Generic;

/// <summary>
/// How far the Contents screen lets the player replay: <c>mainmenu_save_scan_highest_slot</c>
/// (MAINMENU.C:1542), read by the Contents screen at GMAIN.C:433.
/// </summary>
/// <remarks>
/// The furthest chapter of any save in the current save directory, at least 1. A file named
/// <c>SAVE21.GAM</c> there (MAINMENU.C:1575) unlocks all of them: the original writes it, empty, when
/// chapter 9's ending has played (GMAIN.C:749, MAINMENU.C:1589). In a game the chapter being played
/// raises it too (MAINMENU.C:1567).
/// </remarks>
public static class ContentsProgress {
    /// <summary>The slot whose file marks a finished game.</summary>
    public const int FinishedGameSlot = 21;

    /// <summary>What a finished game unlocks: past chapter 9, so chapter 9's ending replays too.</summary>
    public const int FinishedGame = 10;

    /// <param name="savedChapters">The chapter of every readable save in the directory.</param>
    /// <param name="finishedGame">The directory holds <see cref="FinishedGameSlot"/>.</param>
    /// <param name="playingChapter">The chapter of the game being played, 0 with none.</param>
    public static int HighestChapter(IEnumerable<int> savedChapters, bool finishedGame, int playingChapter) {
        int highest = 1;
        if (finishedGame) {
            highest = FinishedGame;
        } else {
            foreach (int chapter in savedChapters) {
                if (chapter > highest) {
                    highest = chapter;
                }
            }
        }
        return playingChapter > highest ? playingChapter : highest;
    }
}
