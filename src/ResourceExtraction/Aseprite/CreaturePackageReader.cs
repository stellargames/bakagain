namespace ResourceExtraction.Aseprite;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameData.Resources;
using GameData.Resources.Animation;
using ResourceExtraction.Imaging;

/// <summary>
/// Builds a <see cref="CreaturePackage"/> from <c>creature.json</c>, the Aseprite sheet JSON and, for an indexed
/// sheet PNG, its <see cref="IndexedImage"/> (TASK-1166, layer 2). Invalid input throws <see cref="InvalidDataException"/>:
/// a <c>creature.json</c> without a positive <c>Scale</c> or with a non-positive <c>PixelSize</c>, a sheet without frames, a frame past the sheet image, a tag past the last frame, or no idle tag.
/// </summary>
public static class CreaturePackageReader {
    private static readonly Regex KindTag = new(@"^([a-z]+)_([0-7])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static CreaturePackage Read(string id, string creatureJson, string sheetJson, IndexedImage? indexed, byte[]? sheetPng = null) {
        var warnings = new List<string>();
        (float scale, double? pixelSize, (int, int)? anchor, Dictionary<string, double> frameSizes, Dictionary<string, OriginalFrameRef> refs, string[] fallbacks) = ReadCreature(id, creatureJson);
        AsepriteSheet sheet = AsepriteReader.Read(sheetJson);
        if (sheet.Frames.Count == 0) {
            throw new InvalidDataException($"Creature package '{id}': the sheet has no frames.");
        }
        AsepriteTag? outOfRange = sheet.Tags.FirstOrDefault(t => t.To >= sheet.Frames.Count);
        if (outOfRange != null) {
            throw new InvalidDataException(
                $"Creature package '{id}': tag '{outOfRange.Name}' runs to frame {outOfRange.To}; the sheet has {sheet.Frames.Count}.");
        }
        string[] unknown = frameSizes.Keys.Where(k => sheet.Frames.All(f => f.Name != k)).ToArray();
        if (unknown.Length > 0) {
            warnings.Add($"Creature package '{id}': creature.json FrameSizes names no frame of the sheet: {string.Join(", ", unknown)}; ignored.");
        }

        string[] kinds = Enum.GetNames(typeof(CreatureAnimationKind));
        foreach (string n in fallbacks.Distinct(StringComparer.OrdinalIgnoreCase).Where(n => !kinds.Contains(n, StringComparer.OrdinalIgnoreCase))) {
            warnings.Add($"Creature package '{id}': creature.json Fallbacks names no animation: '{n}'; ignored.");
        }

        var fromOriginal = new Dictionary<int, OriginalFrameRef>();
        if (refs.Count > 0 && indexed == null) {
            throw new InvalidDataException($"Creature package '{id}': \"FromOriginal\" needs an indexed sheet.");
        }
        if (refs.Count > 0 && scale != 1) {
            throw new InvalidDataException($"Creature package '{id}': \"FromOriginal\" needs \"Scale\": 1, not {scale}.");
        }
        foreach ((string name, OriginalFrameRef r) in refs) {
            int at = sheet.Frames.Select(f => f.Name).ToList().IndexOf(name);
            fromOriginal[at >= 0 ? at : throw new InvalidDataException($"Creature package '{id}': FromOriginal names no frame of the sheet: '{name}'.")] = r;
        }

        // A sheet JSON from another export than its PNG would sample past the image.
        (int W, int H)? image = indexed != null ? (indexed.Width, indexed.Height) : PngSize(sheetPng);
        if (image is (int imageW, int imageH)) {
            AsepriteFrame? off = sheet.Frames.FirstOrDefault(f => f.Frame.X < 0 || f.Frame.Y < 0 || f.Frame.X + f.Frame.W > imageW || f.Frame.Y + f.Frame.H > imageH);
            if (off != null) {
                throw new InvalidDataException($"Creature package '{id}': frame '{off.Name}' leaves the {imageW}x{imageH} sheet image (is the JSON from another export?).");
            }
        }

        AsepriteSlice? slice = sheet.Slices.FirstOrDefault(s => string.Equals(s.Name, "anchor", StringComparison.OrdinalIgnoreCase));
        var frames = sheet.Frames.Select((f, i) => new PackageFrame(
            f.Frame, f.SpriteSourceSize, f.SourceSize,
            SliceAnchor(slice, i) ?? anchor ?? (f.SourceSize.W / 2, f.SourceSize.H),
            CreatureAnimationResolver.MsToTicks(f.DurationMs),
            frameSizes.TryGetValue(f.Name, out double size) ? size : (double?)null, f.Name)).ToList();

        var tags = new Dictionary<string, PackageTag>(StringComparer.OrdinalIgnoreCase);
        foreach (AsepriteTag t in sheet.Tags) {
            Match m = KindTag.Match(t.Name);
            string key = m.Success && Enum.TryParse(m.Groups[1].Value, true, out CreatureAnimationKind _) ? t.Name.ToLowerInvariant() : t.Name;
            tags[key] = new PackageTag(t.From, t.To, t.Direction, TagDuration(id, t, warnings));
        }

        PackageIndexedSheet? indexedSheet = indexed == null ? null
            : new PackageIndexedSheet(indexed.Width, indexed.Height, indexed.Indices, indexed.Palette, indexed.Alpha);
        var package = new CreaturePackage(id) {
            Scale = scale, PixelSize = pixelSize, Anchor = anchor, Frames = frames, Tags = tags,
            IndexedSheet = indexedSheet, FromOriginal = fromOriginal, SheetPng = sheetPng, Warnings = warnings,
        };

        if (CreatureAnimationResolver.LowestFacing(package, CreatureAnimationKind.Idle) == null) {
            throw new InvalidDataException($"Creature package '{id}' has no idle tag (idle_0 .. idle_7).");
        }
        foreach (CreatureAnimationKind kind in Enum.GetValues(typeof(CreatureAnimationKind))) {
            CreatureAnimationResolver.PackageRun? lowest = CreatureAnimationResolver.LowestFacing(package, kind);
            if (lowest == null) {
                if (!fallbacks.Contains(kind.ToString(), StringComparer.OrdinalIgnoreCase)) {
                    warnings.Add($"Creature package '{id}': {kind} has no tag and plays the idle.");
                }
            } else if (!fallbacks.Contains(kind.ToString(), StringComparer.OrdinalIgnoreCase) && Enumerable.Range(0, 8).Any(o => CreatureAnimationResolver.TryRunFor(package, kind, o) == null)) {
                warnings.Add($"Creature package '{id}': {kind} is missing some facings, which play {lowest.Tag} unmirrored.");
            }
        }
        return package;
    }

    // Width and height from the IHDR, or null when the bytes are not a PNG.
    private static (int W, int H)? PngSize(byte[]? png) {
        if (png == null || png.Length < 24 || png[0] != 0x89 || png[1] != (byte)'P' || png[12] != (byte)'I' || png[13] != (byte)'H') {
            return null;
        }
        return ((png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19], (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23]);
    }

    // The slice key for this frame or the last one before it; the pivot is relative to the key's bounds, no pivot = bottom centre.
    private static (int X, int Y)? SliceAnchor(AsepriteSlice? slice, int frame) {
        AsepriteSliceKey? key = slice?.Keys.Where(k => k.Frame <= frame).OrderBy(k => k.Frame).LastOrDefault();
        if (key == null) {
            return null;
        }
        SheetRect b = key.Bounds;
        (int x, int y) = key.Pivot ?? (b.W / 2, b.H);
        return (b.X + x, b.Y + y);
    }

    // Tag user data {"random":[min,max],"first":f} (keys case-insensitive, ms); anything else is one warning and ignored.
    private static AnimationDuration? TagDuration(string id, AsepriteTag t, List<string> warnings) {
        if (string.IsNullOrWhiteSpace(t.Data)) {
            return null;
        }
        try {
            using JsonDocument doc = JsonDocument.Parse(t.Data!);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) {
                throw new FormatException("not an object");
            }
            var d = new AnimationDuration();
            foreach (JsonProperty p in doc.RootElement.EnumerateObject()) {
                if (p.Name.Equals("random", StringComparison.OrdinalIgnoreCase)) {
                    int[] r = p.Value.EnumerateArray().Select(v => v.GetInt32()).ToArray();
                    if (r.Length != 2 || r[0] > r[1]) {
                        throw new FormatException("random must be [min, max]");
                    }
                    (d.Min, d.Max) = (r[0], r[1]);
                } else if (p.Name.Equals("first", StringComparison.OrdinalIgnoreCase)) {
                    d.First = p.Value.GetInt32();
                }
            }
            return d.Min.HasValue || d.First.HasValue ? d : throw new FormatException("neither random nor first");
        } catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException) {
            warnings.Add($"Creature package '{id}': tag '{t.Name}' user data '{t.Data}' is not {{\"random\":[min,max],\"first\":ms}} ({e.Message}); ignored.");
            return null;
        }
    }

    // FrameSizes: {"<frame name>": world units per original pixel}, each positive.
    private static (float Scale, double? PixelSize, (int, int)? Anchor, Dictionary<string, double> FrameSizes, Dictionary<string, OriginalFrameRef> Refs, string[] Fallbacks) ReadCreature(string id, string json) {
        try {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            JsonElement? scaleEl = Prop(root, "Scale"), pixel = Prop(root, "PixelSize"), anchor = Prop(root, "Anchor"), sizes = Prop(root, "FrameSizes");
            float scale = scaleEl?.GetSingle() ?? 0;
            if (!(scale > 0) || float.IsInfinity(scale)) {
                throw new InvalidDataException($"Creature package '{id}': creature.json needs a positive \"Scale\".");
            }
            double? pixelSize = pixel?.GetDouble();
            if (pixelSize != null && !(pixelSize > 0 && !double.IsInfinity(pixelSize.Value))) {
                throw new InvalidDataException($"Creature package '{id}': creature.json \"PixelSize\" must be positive, not {pixelSize}.");
            }
            (int, int)? a = null;
            if (anchor != null) {
                int[] xy = anchor.Value.EnumerateArray().Select(v => v.GetInt32()).ToArray();
                a = xy.Length == 2 ? (xy[0], xy[1]) : throw new InvalidDataException($"Creature package '{id}': \"Anchor\" must be [x, y].");
            }
            var frameSizes = new Dictionary<string, double>(StringComparer.Ordinal);
            if (sizes != null) {
                foreach (JsonProperty f in sizes.Value.EnumerateObject()) {
                    double v = f.Value.GetDouble();
                    frameSizes[f.Name] = v > 0 && !double.IsInfinity(v)
                        ? v
                        : throw new InvalidDataException($"Creature package '{id}': FrameSizes '{f.Name}' must be positive, not {v}.");
                }
            }
            var refs = new Dictionary<string, OriginalFrameRef>(StringComparer.Ordinal);
            if (Prop(root, "FromOriginal") is { } fo) {
                foreach (JsonProperty f in fo.EnumerateObject()) {
                    string image = f.Value.GetProperty("Image").GetString() ?? "";
                    int hash = image.LastIndexOf('#');
                    if (hash <= 0 || !int.TryParse(image.AsSpan(hash + 1), out int index) || index < 0) {
                        throw new InvalidDataException($"Creature package '{id}': FromOriginal '{f.Name}' Image '{image}' must be <sprite>#<index>.");
                    }
                    int[] xy = f.Value.GetProperty("At").EnumerateArray().Select(v => v.GetInt32()).ToArray();
                    refs[f.Name] = new OriginalFrameRef(image.Substring(0, hash), index,
                        xy.Length == 2 ? xy[0] : throw new InvalidDataException($"Creature package '{id}': FromOriginal '{f.Name}' At must be [x, y]."), xy[1]);
                }
            }
            string[] fallbacks = Prop(root, "Fallbacks")?.EnumerateArray().Select(v => v.GetString() ?? "").ToArray() ?? Array.Empty<string>();
            return (scale, pixelSize, a, frameSizes, refs, fallbacks);
        } catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or KeyNotFoundException) {
            throw new InvalidDataException($"Creature package '{id}': creature.json is invalid: {e.Message}", e);
        }
    }

    private static JsonElement? Prop(JsonElement root, string name) {
        if (root.ValueKind != JsonValueKind.Object) {
            throw new InvalidDataException("creature.json must be an object.");
        }
        foreach (JsonProperty p in root.EnumerateObject()) {
            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind != JsonValueKind.Null) {
                return p.Value;
            }
        }
        return null;
    }
}
