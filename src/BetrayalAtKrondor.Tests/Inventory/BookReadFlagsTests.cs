namespace BetrayalAtKrondor.Tests.Inventory;

using GameData.Resources.Inventory;
using System.Collections.Generic;
using Xunit;

/// <summary>The load-time repair of topic flags a book read wrote (TASK-1316).</summary>
public class BookReadFlagsTests {
    private static (List<(int From, int To)> moves, Dictionary<int, int> flags) Run(
        params (int key, int value)[] set) {
        var flags = new Dictionary<int, int>();
        foreach ((int key, int value) in set) {
            flags[key] = value;
        }
        var moves = new List<(int, int)>(BookReadFlags.Repair(
            k => flags.TryGetValue(k, out int v) ? v : 0, (k, v) => flags[k] = v));
        return (moves, flags);
    }

    private static int Get(Dictionary<int, int> flags, int key) => flags.TryGetValue(key, out int v) ? v : 0;

    [Fact]
    public void Repair_MovesSupplies() {
        var (moves, flags) = Run((6706, 1));
        Assert.Equal(new[] { (6706, 6613) }, moves);
        Assert.Equal(0, Get(flags, 6706));
        Assert.Equal(1, Get(flags, 6613));
    }

    [Fact]
    public void Repair_MovesProoflessInns() {
        var (moves, _) = Run((6702, 1));
        Assert.Equal(new[] { (6702, 6609) }, moves);
    }

    [Fact]
    public void Repair_LeavesProvenTopicAlone() {
        var (moves, flags) = Run((6702, 1), (6701, 1));
        Assert.Empty(moves);
        Assert.Equal(1, Get(flags, 6702));
        Assert.Equal(0, Get(flags, 6609));

        (moves, flags) = Run((6708, 1), (8, 1), (256, 1));
        Assert.Empty(moves);
        Assert.Equal(1, Get(flags, 6708));
    }

    [Fact]
    public void Repair_HalfAProofIsNoProof() {
        var (moves, _) = Run((6708, 1), (8, 1));
        Assert.Equal(new[] { (6708, 6615) }, moves);
    }

    [Fact]
    public void Repair_IsIdempotent() {
        var (first, flags) = Run((6706, 1), (6702, 1), (6748, 1));
        Assert.Equal(3, first.Count);
        var second = new List<(int, int)>(BookReadFlags.Repair(
            k => flags.TryGetValue(k, out int v) ? v : 0, (k, v) => flags[k] = v));
        Assert.Empty(second);
    }

    [Fact]
    public void Repair_IgnoresUnlistedKeys() {
        var (moves, flags) = Run((6722, 1), (6726, 1));
        Assert.Empty(moves);
        Assert.Equal(1, Get(flags, 6722));
        Assert.Equal(1, Get(flags, 6726));
    }

    [Fact]
    public void Repair_ExistingNewKeyStaysSet() {
        var (moves, flags) = Run((6706, 1), (6613, 1));
        Assert.Single(moves);
        Assert.Equal(1, Get(flags, 6613));
    }

    [Fact]
    public void Repair_EveryKeyHasANewHome() {
        // Runs on every load: a key with no character 6-9 book behind it would throw there.
        var keys = new List<(int, int)>();
        foreach (int key in BookReadFlags.Repairable.Keys) {
            keys.Add((key, 1));
        }
        var (moves, _) = Run(keys.ToArray());
        Assert.Equal(BookReadFlags.Repairable.Count, moves.Count);
        Assert.All(moves, m => Assert.InRange(m.To, 6600, 6699));
    }

    [Fact]
    public void EveryRepairableKeyIsACharacter6To9BookKeyAtOrAboveTheTopicFlags() {
        foreach (int key in BookReadFlags.Repairable.Keys) {
            Assert.InRange(key, GameData.Resources.Dialog.KeywordAvailability.SuppressedFlagBase, 6799);
        }
        Assert.Equal(19, BookReadFlags.Repairable.Count);
    }
}
