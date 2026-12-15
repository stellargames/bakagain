namespace GameData.Resources.GameState;

using System.Collections.Generic;

/// <summary>
/// How far the Contents screen lets the player replay: <c>saveMenu_scanHighestSlot</c>
/// (saveMenu_scanHighestSlot @0x6fe2e), read by the Contents screen at the original's showTableOfContents @0x210aa.
/// </summary>
/// <remarks>
/// The furthest chapter of any save in the current save directory, at least 1. A file named
/// <c>SAVE21.GAM</c> there (saveMenu_slotIsAtCap @0x6fed9) unlocks all of them: the original writes it, empty, when
/// chapter 9's ending has played (_main @0x21645, the original's saveMenu_slotFileExists @0x6ff2c). In a game the chapter being played
/// raises it too (saveMenu_scanHighestSlot @0x6fe2e).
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
