namespace BetrayalAtKrondor.Tests.Inventory;

using GameData.Resources.Dialog;
using GameData.Resources.Dialog.Actions;
using GameData.Resources.Dialog.Branches;
using GameData.Resources.GameState;
using GameData.Resources.Inventory;
using ResourceExtraction.Extractors.Dialog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

/// <summary>
/// <see cref="BookReadFlags.Repairable"/> checked against every dialog of the original game (TASK-1316).
/// Returns without asserting when no game data is present.
/// </summary>
public class BookReadFlagsGameDataTests {
    private static readonly Lazy<List<Dialog>?> Dialogs = new(Load);

    private static List<Dialog>? Load() {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir) && !File.Exists(Path.Combine(dir, "OriginalGame", "DIAL_Z00.DDX"))) {
            dir = Path.GetDirectoryName(dir);
        }
        if (string.IsNullOrEmpty(dir)) {
            return null;
        }
        var dialogs = new List<Dialog>();
        foreach (string path in Directory.GetFiles(Path.Combine(dir, "OriginalGame"), "DIAL_Z*.DDX").OrderBy(p => p)) {
            using FileStream stream = File.OpenRead(path);
            dialogs.Add(new DdxExtractor().Extract(Path.GetFileName(path), stream));
        }
        return dialogs;
    }

    private static IEnumerable<SetFlagEffect> FlagEffects(DialogEntry e) =>
        e.Actions.OfType<GlobalEffectAction>().Select(a => a.Effect).OfType<SetFlagEffect>();

    private static HashSet<int> Sets(DialogEntry e) =>
        FlagEffects(e).Where(f => f.Set).Select(f => f.Flag).ToHashSet();

    /// <summary>Flags a taken branch requires set: FlagCondition{Set:true}, alone or inside AllOf.</summary>
    private static IEnumerable<int> RequiredSet(Condition? c) => c switch {
        FlagCondition { Set: true } f => new[] { f.Flag },
        AllOf all => all.Conditions.SelectMany(RequiredSet),
        _ => Array.Empty<int>(),
    };

    /// <summary>Every flag a condition names, for the "unused" check.</summary>
    private static IEnumerable<int> Named(Condition? c) => c switch {
        FlagCondition f => new[] { f.Flag },
        RawGlobalCondition r => new[] { r.Key },
        AllOf all => all.Conditions.SelectMany(Named),
        AnyOf any => any.Conditions.SelectMany(Named),
        _ => Array.Empty<int>(),
    };

    private static IEnumerable<int> RelocatedKeys() =>
        from slot in Enumerable.Range(6, 4) from book in Enumerable.Range(126, 7)
        select ItemStatEffects.UsedFlagKey(slot, book);

    private static IEnumerable<int> TopicKeys() =>
        from slot in Enumerable.Range(6, 4) from book in Enumerable.Range(126, 7)
        let key = ItemStatEffects.OriginalUsedFlagKey(slot, book)
        where key >= KeywordAvailability.SuppressedFlagBase
        select key;

    private static HashSet<int> SetByAnyDialog(List<Dialog> dialogs) =>
        dialogs.SelectMany(d => d.Entries).SelectMany(Sets).ToHashSet();

    [Fact]
    public void NoDialogClearsAProofFlag() {
        if (Dialogs.Value is not { } dialogs) {
            return;
        }
        var proofs = BookReadFlags.Repairable.Values.SelectMany(a => a).SelectMany(a => a).ToHashSet();
        var cleared = dialogs.SelectMany(d => d.Entries).SelectMany(FlagEffects)
            .Where(f => !f.Set && proofs.Contains(f.Flag)).Select(f => f.Flag).ToList();
        Assert.Empty(cleared);
    }

    [Fact]
    public void NeverSetKeysAreNeverSet() {
        if (Dialogs.Value is not { } dialogs) {
            return;
        }
        HashSet<int> set = SetByAnyDialog(dialogs);
        Assert.DoesNotContain(BookReadFlags.Repairable, r => r.Value.Length == 0 && set.Contains(r.Key));
    }

    [Fact]
    public void UnlistedTopicKeysHaveSetters() {
        if (Dialogs.Value is not { } dialogs) {
            return;
        }
        HashSet<int> set = SetByAnyDialog(dialogs);
        Assert.DoesNotContain(TopicKeys(), k => !BookReadFlags.Repairable.ContainsKey(k) && !set.Contains(k));
    }

    [Fact]
    public void RelocatedKeysAreUnusedByAnyDialog() {
        if (Dialogs.Value is not { } dialogs) {
            return;
        }
        var named = dialogs.SelectMany(d => d.Entries).SelectMany(e =>
            FlagEffects(e).Select(f => f.Flag)
                .Concat(e.Branches.OfType<ConditionalBranch>().SelectMany(b => Named(b.Condition)))).ToHashSet();
        Assert.DoesNotContain(RelocatedKeys(), named.Contains);
    }

    [Fact]
    public void EverySetterLeavesAProof() {
        if (Dialogs.Value is not { } dialogs) {
            return;
        }
        var failures = new List<string>();
        foreach (Dialog dialog in dialogs) {
            var guaranteed = new Guarantees(dialog, dialogs);
            foreach (DialogEntry e in dialog.Entries) {
                foreach (int key in Sets(e)) {
                    if (!BookReadFlags.Repairable.TryGetValue(key, out int[][]? alternatives) || alternatives.Length == 0) {
                        continue;
                    }
                    HashSet<int> held = guaranteed.At(e);
                    if (!alternatives.Any(alt => alt.All(held.Contains))) {
                        failures.Add($"{dialog.Id} @{e.Offset} sets {key} with no proof (holds {string.Join(",", held)})");
                    }
                }
            }
        }
        Assert.Empty(failures);
    }

    /// <summary>
    /// Flags certainly set when an entry runs: its own sets, plus what holds on EVERY path into it (the
    /// parents' guarantees and the flags the taken branch requires). An entry with an id can be started
    /// directly by the game, so its paths contribute nothing; a cycle contributes nothing either.
    /// </summary>
    private sealed class Guarantees {
        private readonly Dictionary<DialogEntry, List<(DialogEntry Parent, DialogBranchBase Branch)>> _parents = new();
        private readonly Dictionary<DialogEntry, HashSet<int>> _done = new();
        private readonly HashSet<DialogEntry> _visiting = new();

        public Guarantees(Dialog dialog, List<Dialog> all) {
            var byOffset = dialog.Entries.ToDictionary(e => e.Offset);
            var byId = all.SelectMany(d => d.Entries).Where(e => e.Id != null)
                .GroupBy(e => (int)e.Id!.Value).ToDictionary(g => g.Key, g => g.First());
            foreach (DialogEntry parent in all.SelectMany(d => d.Entries)) {
                bool sameDialog = dialog.Entries.Contains(parent);
                foreach (DialogBranchBase b in parent.Branches) {
                    DialogEntry? child = null;
                    if (sameDialog && b.TargetOffset is int off) {
                        byOffset.TryGetValue(off, out child);
                    } else if (b.TargetId is int id) {
                        byId.TryGetValue(id, out child);
                    }
                    if (child != null && byOffset.ContainsKey(child.Offset) && dialog.Entries.Contains(child)) {
                        (_parents.TryGetValue(child, out var list) ? list : _parents[child] = new()).Add((parent, b));
                    }
                }
            }
        }

        public HashSet<int> At(DialogEntry e) {
            if (_done.TryGetValue(e, out HashSet<int>? known)) {
                return known;
            }
            HashSet<int> result = Sets(e);
            if (!_visiting.Add(e)) {
                return new HashSet<int>();
            }
            if (e.Id == null && _parents.TryGetValue(e, out var parents)) {
                HashSet<int>? common = null;
                foreach ((DialogEntry parent, DialogBranchBase branch) in parents) {
                    var path = new HashSet<int>(At(parent));
                    if (branch is ConditionalBranch c) {
                        path.UnionWith(RequiredSet(c.Condition));
                    }
                    if (common == null) {
                        common = path;
                    } else {
                        common.IntersectWith(path);
                    }
                }
                result.UnionWith(common!);
            }
            _visiting.Remove(e);
            _done[e] = result;
            return result;
        }
    }
}
