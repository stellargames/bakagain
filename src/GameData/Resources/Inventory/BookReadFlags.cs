namespace GameData.Resources.Inventory;

using System;
using System.Collections.Generic;

/// <summary>
/// Repairs the topic-withdrawn flags a book read wrote in a save (TASK-1316, a port-only repair).
/// </summary>
/// <remarks>
/// In the original game a book read by characters 6-9 sets <c>6476 + (slot-1)*20 + book</c>
/// (<c>itemUse_applyStatEffects @0x5991f</c>), which lands on 6700+, the flags
/// <c>EvaluateDialogCondition @0x4acc1</c> reads as "topic withdrawn". <see cref="ItemStatEffects.UsedFlagKey"/>
/// no longer writes there; this moves the bits old saves already carry.
/// <para><b>Telling a book bit from a dialog bit.</b> A dialog that withdraws one of these topics always
/// sets other flags too (or needs them on every path to it), and nothing clears those; a book read sets
/// its one bit. So a set key none of whose proofs hold came from a book. Keys no dialog ever sets have no
/// proofs and always move. The table is checked against every dialog by
/// <c>BookReadFlagsGameDataTests</c>.</para>
/// </remarks>
public static class BookReadFlags {
    private static readonly int[][] AlwaysABook = Array.Empty<int[]>();

    /// <summary>Original key -> proof alternatives; each alternative's flags must ALL be set. Empty: always a book.</summary>
    public static IReadOnlyDictionary<int, int[][]> Repairable { get; } = new Dictionary<int, int[][]> {
        // Patrus (character 6), books 126-132.
        [6702] = new[] { new[] { 6701 }, new[] { 6788 } },              // Inns: DIAL_Z20 @1146
        [6703] = new[] { new[] { 6701 }, new[] { 6788 } },              // Empty Houses: DIAL_Z20 @1146
        [6704] = new[] { new[] { 7401 }, new[] { 6749 }, new[] { 6753 }, new[] { 6824 } },   // Hands: DIAL_Z19 1900017
        [6705] = AlwaysABook,                                           // Lost Items
        [6706] = AlwaysABook,                                           // Supplies
        [6707] = new[] { new[] { 6710 }, new[] { 6711 }, new[] { 6774 }, new[] { 6775 }, new[] { 8, 256 } },  // The Fife
        [6708] = new[] { new[] { 8, 256 } },                            // Craig: DIAL_Z19 @96446 only
        // Characters 7-9: only the keys no dialog sets.
        [6724] = AlwaysABook, [6725] = AlwaysABook, [6727] = AlwaysABook, [6728] = AlwaysABook,
        [6742] = AlwaysABook, [6744] = AlwaysABook, [6746] = AlwaysABook, [6747] = AlwaysABook,
        [6748] = AlwaysABook, [6762] = AlwaysABook, [6767] = AlwaysABook, [6768] = AlwaysABook,
    };

    /// <summary>
    /// Moves every set <see cref="Repairable"/> key with no proof to its new book-read key.
    /// Idempotent: a moved key reads 0 afterwards.
    /// </summary>
    /// <returns>The moves made, original key to new key.</returns>
    public static IReadOnlyList<(int From, int To)> Repair(Func<int, int> read, Action<int, int> write) {
        if (read == null || write == null) {
            throw new ArgumentNullException(read == null ? nameof(read) : nameof(write));
        }
        var moves = new List<(int, int)>();
        foreach (KeyValuePair<int, int[][]> entry in Repairable) {
            if (read(entry.Key) == 0 || Array.Exists(entry.Value, alt => Array.TrueForAll(alt, f => read(f) != 0))) {
                continue;
            }
            int to = NewKeyFor(entry.Key);
            write(entry.Key, 0);
            write(to, 1);
            moves.Add((entry.Key, to));
        }
        return moves;
    }

    private static int NewKeyFor(int originalKey) {
        for (int slot = 6; slot <= 9; slot++) {
            for (int book = 126; book <= 132; book++) {
                if (ItemStatEffects.OriginalUsedFlagKey(slot, book) == originalKey) {
                    return ItemStatEffects.UsedFlagKey(slot, book);
                }
            }
        }
        throw new InvalidOperationException($"{originalKey} is not a character 6-9 book key");
    }
}
