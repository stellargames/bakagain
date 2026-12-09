namespace GameData.Resources.GameState;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// What Enhanced mode keeps beside a save (<c>SAVE01.GAM</c> → <c>SAVE01.enhanced.json</c>): the player's map
/// notes and the above-ground fog of war (TASK-873, docs/specs/2026-10-15-enhanced-map-notes-and-fog-design.md).
/// Nothing goes into the <c>.GAM</c>, so the original keeps loading the port's saves. A save without the file
/// has no notes and no fog.
/// </summary>
public sealed class EnhancedSaveData {
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    public List<MapNote> Notes { get; set; } = new();

    public FogOfWar Fog { get; set; } = new();

    /// <summary>Nothing to write: no notes, and a game that does not track its fog.</summary>
    [JsonIgnore]
    public bool IsEmpty => Notes.Count == 0 && !Fog.Tracked;

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary><c>SAVE01.GAM</c> → <c>SAVE01.enhanced.json</c>, beside it.</summary>
    public static string SidecarPath(string savePath) => System.IO.Path.ChangeExtension(savePath, ".enhanced.json");

    /// <summary>The save's sidecar, or an empty record when there is none or it cannot be read.</summary>
    public static EnhancedSaveData Read(string savePath) {
        string path = SidecarPath(savePath);
        try {
            return System.IO.File.Exists(path) ? FromJson(System.IO.File.ReadAllText(path)) : new EnhancedSaveData();
        } catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) {
            return new EnhancedSaveData();
        }
    }

    /// <summary>Writes the sidecar beside the save, or removes a previous one when there is nothing to keep, so
    /// a stale file is never taken for this save's.</summary>
    public void Write(string savePath) {
        string path = SidecarPath(savePath);
        if (IsEmpty) {
            if (System.IO.File.Exists(path)) {
                System.IO.File.Delete(path);
            }
            return;
        }
        SafeFile.WriteAllText(path, ToJson());
    }

    /// <summary>The file's contents, or an empty record when it is missing or unreadable (never a failed load).</summary>
    public static EnhancedSaveData FromJson(string? json) {
        if (string.IsNullOrWhiteSpace(json)) {
            return new EnhancedSaveData();
        }
        try {
            EnhancedSaveData? data = JsonSerializer.Deserialize<EnhancedSaveData>(json!, Options);
            if (data == null) {
                return new EnhancedSaveData();
            }
            data.Notes ??= new List<MapNote>();
            data.Fog ??= new FogOfWar();
            return data;
        } catch (JsonException) {
            return new EnhancedSaveData();
        }
    }

    private static readonly JsonSerializerOptions Options = new() {
        Converters = { new JsonStringEnumConverter() },
    };
}

/// <summary>The six note icons.</summary>
public enum MapNoteIcon {
    Pin,
    Chest,
    Danger,
    Quest,
    Shop,
    Camp,
}

/// <summary>One note the player pinned to the map: where, which icon, and a short text.</summary>
public sealed class MapNote {
    public const int MaxTextLength = 60;

    private string _text = "";

    public int Zone { get; set; }

    /// <summary>World position, in the same units as the party's.</summary>
    public int X { get; set; }

    public int Y { get; set; }

    public MapNoteIcon Icon { get; set; }

    public string Text {
        get => _text;
        set => _text = value == null ? "" : value.Length > MaxTextLength ? value.Substring(0, MaxTextLength) : value;
    }
}

/// <summary>
/// Which movement cells of each zone the party has been near. One bit per cell, 40 × 40 cells per map tile,
/// stored per visited tile as a 200-byte bitset (base64 in the file). An untracked game (a save from before
/// the sidecar existed) reports everything as revealed.
/// </summary>
public sealed class FogOfWar {
    /// <summary>A movement cell, in world units.</summary>
    public const int CellSize = 1600;

    public const int CellsPerTile = 40;

    private const int BytesPerTile = CellsPerTile * CellsPerTile / 8;

    private readonly Dictionary<(int Zone, int TileX, int TileY), byte[]> _tiles = new();

    /// <summary>The game records its fog. A new game sets it; a save loaded without a sidecar does not.</summary>
    public bool Tracked { get; set; }

    /// <summary>The bitsets as written to the file: key "zone:tileX:tileY", value base64.</summary>
    public Dictionary<string, string> Tiles {
        get {
            var outMap = new Dictionary<string, string>();
            foreach (KeyValuePair<(int Zone, int TileX, int TileY), byte[]> t in _tiles) {
                outMap[$"{t.Key.Zone}:{t.Key.TileX}:{t.Key.TileY}"] = Convert.ToBase64String(t.Value);
            }
            return outMap;
        }
        set {
            _tiles.Clear();
            if (value == null) {
                return;
            }
            foreach (KeyValuePair<string, string> t in value) {
                string[] k = t.Key.Split(':');
                if (k.Length != 3 || !int.TryParse(k[0], out int z) || !int.TryParse(k[1], out int tx)
                    || !int.TryParse(k[2], out int ty)) {
                    continue;
                }
                byte[] bits;
                try {
                    bits = Convert.FromBase64String(t.Value ?? "");
                } catch (FormatException) {
                    continue;
                }
                if (bits.Length == BytesPerTile) {
                    _tiles[(z, tx, ty)] = bits;
                }
            }
        }
    }

    /// <summary>Whether a cell (world position / <see cref="CellSize"/>) has been seen. Always true untracked.</summary>
    public bool IsRevealed(int zone, int cellX, int cellY) {
        if (!Tracked) {
            return true;
        }
        if (cellX < 0 || cellY < 0
            || !_tiles.TryGetValue((zone, cellX / CellsPerTile, cellY / CellsPerTile), out byte[] bits)) {
            return false;
        }
        int bit = cellY % CellsPerTile * CellsPerTile + cellX % CellsPerTile;
        return (bits[bit >> 3] & (1 << (bit & 7))) != 0;
    }

    /// <summary>A <paramref name="size"/>-square window of cells from (<paramref name="cellX0"/>, <paramref name="cellY0"/>),
    /// row-major from the low corner: 0 where seen, 255 where still fogged. All 0 untracked.</summary>
    public byte[] FogMask(int zone, int cellX0, int cellY0, int size) {
        var mask = new byte[size * size];
        for (int y = 0; y < size; y++) {
            for (int x = 0; x < size; x++) {
                mask[y * size + x] = IsRevealed(zone, cellX0 + x, cellY0 + y) ? (byte)0 : (byte)255;
            }
        }
        return mask;
    }

    /// <summary>Marks every cell whose centre lies within <paramref name="radiusCells"/> cells of the party's
    /// cell. Returns whether any cell was new.</summary>
    public bool Reveal(int zone, int worldX, int worldY, int radiusCells) {
        if (worldX < 0 || worldY < 0) {
            return false;
        }
        int cx = worldX / CellSize, cy = worldY / CellSize;
        bool changed = false;
        for (int dy = -radiusCells; dy <= radiusCells; dy++) {
            for (int dx = -radiusCells; dx <= radiusCells; dx++) {
                int x = cx + dx, y = cy + dy;
                if (dx * dx + dy * dy > radiusCells * radiusCells || x < 0 || y < 0) {
                    continue;
                }
                var key = (zone, x / CellsPerTile, y / CellsPerTile);
                if (!_tiles.TryGetValue(key, out byte[] bits)) {
                    bits = new byte[BytesPerTile];
                    _tiles[key] = bits;
                }
                int bit = y % CellsPerTile * CellsPerTile + x % CellsPerTile;
                byte mask = (byte)(1 << (bit & 7));
                if ((bits[bit >> 3] & mask) == 0) {
                    bits[bit >> 3] |= mask;
                    changed = true;
                }
            }
        }
        return changed;
    }
}
