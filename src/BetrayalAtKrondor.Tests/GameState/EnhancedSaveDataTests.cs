namespace BetrayalAtKrondor.Tests.GameState;

using GameData.Resources.GameState;
using Xunit;

/// <summary>The Enhanced sidecar beside a save: map notes and the above-ground fog (TASK-873).</summary>
public class EnhancedSaveDataTests {
    private const int Cell = FogOfWar.CellSize;

    [Fact]
    public void NotesAndFogSurviveARoundTrip() {
        var data = new EnhancedSaveData();
        data.Notes.Add(new MapNote { Zone = 1, X = 700000, Y = 800000, Icon = MapNoteIcon.Danger, Text = "trolls" });
        data.Fog.Tracked = true;
        data.Fog.Reveal(1, 700000, 800000, 6);

        EnhancedSaveData back = EnhancedSaveData.FromJson(data.ToJson());

        MapNote note = Assert.Single(back.Notes);
        Assert.Equal((1, 700000, 800000, MapNoteIcon.Danger, "trolls"), (note.Zone, note.X, note.Y, note.Icon, note.Text));
        Assert.True(back.Fog.Tracked);
        Assert.True(back.Fog.IsRevealed(1, 700000 / Cell, 800000 / Cell));
        Assert.False(back.Fog.IsRevealed(1, 700000 / Cell + 7, 800000 / Cell));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{not json")]
    [InlineData("[1,2]")]
    public void AMissingOrBrokenFileIsEmpty(string? json) {
        EnhancedSaveData data = EnhancedSaveData.FromJson(json);

        Assert.Empty(data.Notes);
        Assert.False(data.Fog.Tracked);
        Assert.True(data.IsEmpty);
    }

    [Fact]
    public void AnUntrackedGameIsNotFogged() {
        var fog = new FogOfWar();

        Assert.True(fog.IsRevealed(1, 5, 5));
    }

    [Fact]
    public void RevealMarksExactlyTheCellsWithinTheRadiusAcrossATileEdge() {
        var fog = new FogOfWar { Tracked = true };
        // The party in the first cell of tile (11, 12): half the circle lies in tile (10, 12).
        int cx = 11 * FogOfWar.CellsPerTile, cy = 12 * FogOfWar.CellsPerTile + 20;

        bool changed = fog.Reveal(3, cx * Cell + Cell / 2, cy * Cell + Cell / 2, 2);

        Assert.True(changed);
        for (int dx = -3; dx <= 3; dx++) {
            for (int dy = -3; dy <= 3; dy++) {
                Assert.Equal(dx * dx + dy * dy <= 4, fog.IsRevealed(3, cx + dx, cy + dy));
            }
        }
        Assert.False(fog.IsRevealed(4, cx, cy)); // another zone is untouched
        Assert.False(fog.Reveal(3, cx * Cell + Cell / 2, cy * Cell + Cell / 2, 2)); // nothing new
    }

    [Fact]
    public void ANoteKeepsSixtyCharacters() {
        var note = new MapNote { Text = new string('x', 80) };

        Assert.Equal(MapNote.MaxTextLength, note.Text.Length);
        Assert.Equal(60, MapNote.MaxTextLength);
    }

    [Fact]
    public void ATrackedGameWithNothingSeenStillHoldsSomething() {
        // A new game must write its sidecar so the next load knows it is fogged.
        Assert.False(new EnhancedSaveData { Fog = { Tracked = true } }.IsEmpty);
    }

    [Fact]
    public void TheFileSitsBesideTheSaveAndIsRemovedWhenThereIsNothingToKeep() {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "enh-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try {
            string save = System.IO.Path.Combine(dir, "SAVE01.GAM");
            string side = EnhancedSaveData.SidecarPath(save);
            Assert.Equal(System.IO.Path.Combine(dir, "SAVE01.enhanced.json"), side);

            var data = new EnhancedSaveData { Fog = { Tracked = true } };
            data.Notes.Add(new MapNote { Zone = 2, X = 1, Y = 2, Text = "camp" });
            data.Write(save);
            Assert.Equal("camp", Assert.Single(EnhancedSaveData.Read(save).Notes).Text);

            new EnhancedSaveData().Write(save); // an untracked game with no notes: a stale file must not survive
            Assert.False(System.IO.File.Exists(side));
            Assert.True(EnhancedSaveData.Read(save).IsEmpty);
        } finally {
            System.IO.Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TheMaskIsClearWhereSeenAndFoggedElsewhere() {
        var fog = new FogOfWar { Tracked = true };
        fog.Reveal(1, 50 * Cell + 10, 60 * Cell + 10, 0); // one cell: (50, 60)

        byte[] mask = fog.FogMask(1, 49, 59, 3);

        Assert.Equal(new byte[] { 255, 255, 255, 255, 0, 255, 255, 255, 255 }, mask);
        Assert.All(new FogOfWar().FogMask(1, 0, 0, 4), b => Assert.Equal(0, b));
    }
}
