namespace BetrayalAtKrondor.Tests.Oracles;

using FsCheck;
using FsCheck.Fluent;
using GameData.Resources.Data;
using GameData.Resources.GameState;
using ResourceExtraction;
using ResourceExtraction.Extractors;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

/// <summary>
/// ORACLE: story flags survive a save. Owns the flag blocks <see cref="SaveGameWriter"/> writes and the
/// flag reads of <see cref="SaveGameStateData.TryGetGlobalValue"/>, checked against a model built from the
/// original's own arithmetic (GetGlobalValue @0x42250 read write).
/// </summary>
/// <remarks>
/// Laws approved by the owner 2026-12-10:
/// 1. Round trip: every id the original keeps a bit for reads back the last value written, after reload.
/// 2. Right bit, nothing else: the save differs from a no-edit save in exactly those bits.
/// 3. No bit, no change: an id the original keeps no bit for changes no saved byte and reads 0.
///    (8500-8503 and the high ids on bit 8 or -1; also the high ids past row 49, which the original
///    writes outside its 50-byte block and the port refuses by the owner's decision, 2026-12-10.)
/// 4. No edits, no change: both blocks come out byte for byte as they went in.
/// 5. No throw for any id 0..65535 and any value.
/// Histories are a list of writes collapsed last-wins, as <c>GameSession._flagOverlay</c> collapses them.
/// Limit: does not own the live session overlay itself (Unity side); it owns
/// <see cref="GlobalFlagLayout.KeepsNoBit"/>, the predicate the overlay refuses by.
/// </remarks>
public class StoryFlagSaveOracle {
    private const int Header = SaveGameOffsets.HeaderSize;
    private const int Lo = SaveGameOffsets.GlobalFlags;
    private const int Hi = SaveGameOffsets.GlobalFlags2;

    private static readonly Config Runs = Config.QuickThrowOnFailure.WithMaxTest(300);

    // ---- the model: the original game, in 16-bit unsigned arithmetic ----

    /// <summary>Byte offset in the body and bit of <paramref name="id"/>, or null if no bit holds it.</summary>
    internal static (int offset, int bit)? Model(int id) {
        if (id < 0 || id > 0xffff) return null;
        if (id < 0x2134) return (Lo + (id >> 3), id & 7);
        if (id < 0xdac0) return null;
        int cx = (id + 0x2540) & 0xffff, row = cx / 10, w = cx % 10 - 1;
        if (w < 0 || w > 7) return null;            // bit -1 shifts out, bit 8 is truncated: a no-op
        return row < 50 ? (Hi + row, w) : null;      // past row 49: refused (owner, 2026-12-10)
    }

    // ---- driver ----

    private static readonly SaveGameFields Fields = new(
        Chapter: 1, PartyGold: 0, GameTime: 0, TimeSnapshot: 0, PaletteEventMask: 0,
        PartyDeathState: 0, ChapterTransitionPending: 0, PreviousZone: 0, CurrentZone: 1,
        WorldX: 0, WorldY: 0, PositionX: 0, PositionY: 0, PositionZ: 0, Rotation: 0);

    private static byte[] Save(byte[] body, Dictionary<int, int>? edits) =>
        SaveGameWriter.Write(body, Fields, "oracle", 0, 0, 0, globalFlagEdits: edits).Bytes;

    private static SaveGameStateData Load(byte[] file) =>
        new SaveGameExtractor().Extract("oracle", new MemoryStream(file)).Data!.StateData;

    // ---- generators ----

    private static readonly byte[][] ShippedBodies = FindShippedBodies();

    private static byte[][] FindShippedBodies() {
        string? dir = System.AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir) && !Directory.Exists(Path.Combine(dir, "OriginalGame", "GAMES"))) {
            dir = Path.GetDirectoryName(dir);
        }
        if (string.IsNullOrEmpty(dir)) return System.Array.Empty<byte[]>();
        return Directory.EnumerateFiles(Path.Combine(dir, "OriginalGame", "GAMES"), "*.GAM", SearchOption.AllDirectories)
            .OrderBy(f => f, System.StringComparer.Ordinal).Take(64)
            .Select(File.ReadAllBytes)
            .Where(b => b.Length == Header + SaveGameOffsets.BodySize)
            .Select(b => b[Header..]).ToArray();
    }

    /// <summary>A shipped save when the game data is present, else a blank body; both with noise in the blocks.</summary>
    private static Gen<byte[]> Body() {
        Gen<byte[]> start = ShippedBodies.Length > 0
            ? Gen.Elements(ShippedBodies).Select(b => (byte[])b.Clone())
            : Gen.Constant(0).Select(_ => new byte[SaveGameOffsets.BodySize]);
        return from body in start
               from noise in Gen.Choose(0, 255).ArrayOf(SaveGameOffsets.GlobalFlagsSize + SaveGameOffsets.GlobalFlags2Size)
               from useNoise in Gen.Elements(true, false)
               select useNoise ? WithNoise(body, noise) : body;
    }

    private static byte[] WithNoise(byte[] body, int[] noise) {
        for (int i = 0; i < noise.Length; i++) body[Lo + i] = (byte)noise[i];
        return body;
    }

    /// <summary>Ids weighted to the edges where bands and rows meet, plus anywhere at all.</summary>
    private static readonly Gen<int> Id = Gen.Frequency(
        (4, Gen.Choose(0, 0x2133)),
        (2, Gen.Choose(0x2134 - 8, 0x2134 + 8)),
        (4, Gen.Choose(0xdac0, 0xdac0 + 499)),
        (2, Gen.Choose(0xdac0 + 490, 0xdac0 + 520)),
        (1, Gen.Choose(0xdac0, 0xffff)),
        (1, Gen.Choose(0, 0xffff)));

    private static readonly Gen<int> Value = Gen.Frequency((4, Gen.Elements(0, 1)), (1, Gen.Choose(int.MinValue, int.MaxValue)));

    private static readonly Gen<(int id, int value)[]> History =
        Gen.Zip(Id, Value).Select(t => (t.Item1, t.Item2)).ArrayOf();

    private static Dictionary<int, int> Collapse((int id, int value)[] history) {
        var edits = new Dictionary<int, int>();
        foreach ((int id, int value) in history) edits[id] = value;
        return edits;
    }

    private static bool Bit(byte[] file, (int offset, int bit) at) => ((file[Header + at.offset] >> at.bit) & 1) != 0;

    // ---- laws ----

    [Fact]
    public void Law1_EveryIdWithABitReadsBackTheLastValueWritten() {
        Prop.ForAll(Gen.Zip(Body(), History).ToArbitrary(), t => {
            var edits = Collapse(t.Item2);
            SaveGameStateData state = Load(Save(t.Item1, edits));
            foreach ((int id, int value) in edits) {
                if (Model(id) is null) continue;
                int? read = state.TryGetGlobalValue(id);
                Assert.True(read == (value != 0 ? 1 : 0), $"id {id}: wrote {value}, read {read?.ToString() ?? "null"}");
            }
        }).Check(Runs);
    }

    [Fact]
    public void Law2_TheSaveDiffersInExactlyTheModelsBits() {
        Prop.ForAll(Gen.Zip(Body(), History).ToArbitrary(), t => {
            var edits = Collapse(t.Item2);
            byte[] expected = Save(t.Item1, null);
            foreach ((int id, int value) in edits) {
                if (Model(id) is not { } at) continue;
                if (value != 0) expected[Header + at.offset] |= (byte)(1 << at.bit);
                else expected[Header + at.offset] &= (byte)~(1 << at.bit);
            }
            byte[] actual = Save(t.Item1, edits);
            int diff = Enumerable.Range(0, actual.Length).FirstOrDefault(i => actual[i] != expected[i], -1);
            Assert.True(diff < 0, $"file byte {diff} (body {diff - Header}): expected {(diff < 0 ? 0 : expected[diff]):X2}, got {(diff < 0 ? 0 : actual[diff]):X2}");
        }).Check(Runs);
    }

    [Fact]
    public void Law3_AnIdWithNoBitChangesNothingInTheSaveAndReadsZero() {
        Gen<int> noBit = Id.Where(id => Model(id) is null && (id < 0x2134 + 4 || id >= 0xdac0));
        Gen<(byte[], int, int)> cases = from b in Body() from i in noBit from v in Value select (b, i, v);
        Prop.ForAll(cases.ToArbitrary(), t => {
            (byte[] body, int id, int value) = t;
            byte[] untouched = Save(body, null);
            byte[] written = Save(body, new Dictionary<int, int> { [id] = value });
            Assert.True(untouched.SequenceEqual(written), $"id {id}={value} changed the save");
            var claimed = SaveGameWriter.Write(body, Fields, "oracle", 0, 0, 0,
                globalFlagEdits: new Dictionary<int, int> { [id] = value }).Coverage.AuthoredRanges;
            Assert.True(!claimed.Any(r => r.Offset <= Lo && Lo < r.Offset + r.Length),
                $"id {id}={value} wrote nothing but the save claims the flag blocks as authored");
            int? read = Load(written).TryGetGlobalValue(id);
            Assert.True(read == 0, $"id {id} has no bit in the original (GetGlobalValue @0x42250 -> the original's dialog_evaluatePartyCondition @0x40b39) but read {read}");
        }).Check(Runs);
    }

    [Fact]
    public void Law3_TheSessionKeepsNoValueTheSaveDrops() {
        for (int id = 0; id <= 0xffff; id++) {
            bool inABand = id < 0x2134 + 4 || id >= 0xdac0;
            Assert.True(GlobalFlagLayout.KeepsNoBit(id) == (inABand && Model(id) is null),
                $"id {id}: KeepsNoBit says {GlobalFlagLayout.KeepsNoBit(id)}; the session overlay must keep exactly what the save keeps");
        }
    }

    [Fact]
    public void Law4_NoEditsLeavesBothBlocksAsTheyCameIn() {
        Prop.ForAll(Body().ToArbitrary(), body => {
            byte[] file = Save(body, null);
            for (int i = Lo; i < Hi + SaveGameOffsets.GlobalFlags2Size; i++) {
                Assert.True(file[Header + i] == body[i], $"body byte {i}");
            }
        }).Check(Runs);
    }

    [Fact]
    public void Law5_NoIdAndNoValueThrows() {
        byte[] body = ShippedBodies.FirstOrDefault() ?? new byte[SaveGameOffsets.BodySize];
        SaveGameStateData state = Load(Save(body, null));
        for (int id = 0; id <= 0xffff; id++) {
            state.TryGetGlobalValue(id);
            GlobalFlagLayout.TryWrite(new byte[SaveGameOffsets.GlobalFlagsSize], new byte[SaveGameOffsets.GlobalFlags2Size], id, true);
        }
        Prop.ForAll(Gen.Zip(Gen.Choose(int.MinValue, int.MaxValue), Value).ToArbitrary(),
            t => { Save(body, new Dictionary<int, int> { [t.Item1] = t.Item2 }); }).Check(Runs);
    }

    // ---- calibration: the model agrees with the cases the existing tests and the live original pinned ----

    [Fact]
    public void Calibration_TheModelPutsKnownFlagsWhereTheOriginalDoes() {
        Assert.Equal((Hi + 1, 2), Model(56013));     // AHighFlagReachesTheTENPERBYTEPosition
        Assert.Equal((Hi + 0, 0), Model(56001));
        Assert.Equal((Hi + 40, 3), Model(56404));
        Assert.Null(Model(56000));
        Assert.Null(Model(56009));
        Assert.Equal((Lo + 8127 / 8, 8127 % 8), Model(8127));
        Assert.Equal((Lo + 6480 / 8, 0), Model(6480));  // read live in the original at 0x3E5B6, 2026-09-20
        Assert.Null(Model(8500));
    }
}
