namespace ResourceExtraction.Aseprite;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using GameData.Resources.Animation;
using GameData.Resources.Combat;
using GameData.Resources.Creature;
using GameData.Resources.Image;
using GameData.Resources.World;
using ResourceExtraction.Extractors;
using ResourceExtraction.Imaging;
using ResourceExtraction.Providers;

/// <summary>
/// <c>export-creature</c> (TASK-1166): writes an ORIGINAL creature as a creature package (Aseprite sheet + JSON +
/// <c>creature.json</c>) that loads back and plays like the original. For every animation of the shipped rules and
/// every facing the original has (Five: octants 0..4, Three: 0, 2, 4) the tag <c>&lt;kind&gt;_&lt;octant&gt;</c> holds
/// the faces the original's run shows (<see cref="CreatureAnimationResolver.RunFor(CreatureAnimationRules, CreatureAnimationKind, int)"/>
/// over the creature's COMBAT.TBL mesh for the slot), at original pixel size, every frame on one untrimmed canvas
/// with its TBL anchor on the canvas's <c>anchor</c> slice pivot. One row per tag, <see cref="Gap"/> transparent
/// pixels between frames and around the edge. Indexed with Z01.PAL (index 0 transparent) unless RGBA. Each frame's world
/// size per original pixel is its face's own (<c>FrameSizes</c>), as the original sizes every frame by its own SizeScale.
/// </summary>
public static class CreatureExporter {
    /// <summary>Transparent pixels between frames and around the sheet, so a mipmapped redraw does not bleed.</summary>
    public const int Gap = 2;

    /// <summary>Exports <paramref name="setOrNumber"/> into <c>&lt;outDir&gt;/Creatures/&lt;SET or n&gt;/</c>: a drawing set
    /// (<c>GOB</c>, base colours, for every twin), a creature number (that creature; with <paramref name="rgba"/> in its
    /// own colour set), or <c>all</c> (every drawing set). A set (and <c>all</c>) also writes <c>Creatures/&lt;n&gt;/</c> for each
    /// twin drawn from other bitmaps than the set's first creature (MOR4 for MOR3), so every creature is reproduced.
    /// <c>creature.json</c> carries each frame's own size (<c>FrameSizes</c>). Returns the folders written.</summary>
    public static IReadOnlyList<string> Export(GeneralResourceProvider provider, string setOrNumber, string outDir, bool rgba, bool byReference = false) {
        if (rgba && byReference) {
            throw new ArgumentException("A by-reference package is indexed: --rgba and --by-reference do not combine.");
        }
        var source = new Source(provider);
        List<CreatureSprite> creatures = source.Bitmaps.Creatures
            .Where(c => c.SpriteKeys.Count > 0 && source.EntryFor(c.CreatureId) != null)
            .OrderBy(c => c.CreatureId).ToList();

        var targets = new List<(string Id, CreatureSprite Creature, bool OwnColours)>();
        if (int.TryParse(setOrNumber, NumberStyles.None, CultureInfo.InvariantCulture, out int number)) {
            CreatureSprite c = creatures.FirstOrDefault(x => x.CreatureId == number)
                ?? throw new ArgumentException($"Creature {number} has no bitmaps or no COMBAT.TBL entry.");
            targets.Add((number.ToString(CultureInfo.InvariantCulture), c, rgba));
        } else {
            bool all = string.Equals(setOrNumber, "all", StringComparison.OrdinalIgnoreCase);
            var sets = creatures.GroupBy(c => SetOf(c.SpriteKeys[0]))
                .Where(g => all || string.Equals(g.Key, setOrNumber, StringComparison.OrdinalIgnoreCase)).ToList();
            if (sets.Count == 0) {
                throw new ArgumentException($"No creature is drawn from a set '{setOrNumber}'.");
            }
            foreach (IGrouping<string, CreatureSprite> set in sets) {
                // The set's package draws every twin from its first creature's bitmaps; a twin drawn from other bitmaps
                // (MOR4 for MOR3: another crossbow, wind-up and cast) gets its own, which the game looks up first.
                CreatureSprite first = set.First();
                targets.Add((set.Key, first, false));
                targets.AddRange(set.Skip(1).Where(t => !BaseStems(t).SequenceEqual(BaseStems(first)))
                    .Select(t => (t.CreatureId.ToString(CultureInfo.InvariantCulture), t, false)));
            }
        }

        var written = new List<string>();
        foreach ((string id, CreatureSprite creature, bool ownColours) in targets) {
            string dir = Path.Combine(outDir, "Creatures", id);
            Directory.CreateDirectory(dir);
            ExportOne(source, id, creature, ownColours, rgba, byReference, dir);
            written.Add(dir);
        }
        return written;
    }

    /// <summary>The bitmap faces of <paramref name="run"/> the game can draw. A face in the run that is not a bitmap face
    /// fails the export naming <paramref name="what"/> (the run would silently lose a frame the original has). The
    /// original's own gaps are kept as the game draws them, not failed: a run cut short by the mesh's end (three wyverns
    /// and the spider ship 14 faces, one short of idle_4's last frame) and a bitmap the set lacks (creature 35's crossbow
    /// octant 1 names bitmaps 6 and 7 of a 6-image set), so all 43 creatures export.</summary>
    public static List<SpriteBMeshFace> RunFaces(IReadOnlyList<MeshFaceRecord> faces, OriginalRun run, int imageCount, string what) {
        List<MeshFaceRecord> inRun = faces.Skip(run.Start).Take(run.Frames).ToList();
        MeshFaceRecord? odd = inRun.FirstOrDefault(f => f is not SpriteBMeshFace);
        if (odd != null) {
            throw new InvalidDataException(
                $"{what}: face {run.Start + inRun.IndexOf(odd)} of the run is a {odd.GetType().Name}, not a bitmap face.");
        }
        return inRun.Cast<SpriteBMeshFace>().Where(f => f.BitmapIndex < imageCount).ToList();
    }

    /// <summary>A drawing set's name: the first sprite key without its colour set and bitmap digit (GNT1_CS4 → GNT), as
    /// the game's package lookup takes it.</summary>
    public static string SetOf(string spriteKey) =>
        CreatureColorSet.ParseVariantKey(spriteKey).baseStem.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');

    private static IEnumerable<string> BaseStems(CreatureSprite c) => c.SpriteKeys.Select(k => CreatureColorSet.ParseVariantKey(k).baseStem);

    /// <summary>A face's picture at original pixels and its own world units per original pixel; <c>Key</c> and the face's
    /// bitmap index name where it came from (the key carries the colour set when drawn in its own colours).</summary>
    private sealed record Picture(string Tag, AnimationRule Rule, SpriteBMeshFace Face, int W, int H, byte[] Pixels, double Size, string Key);

    private static void ExportOne(Source source, string id, CreatureSprite creature, bool ownColours, bool rgba, bool byReference, string dir) {
        ZoneTableEntry entry = source.EntryFor(creature.CreatureId)!;
        IReadOnlyList<MeshRecord> meshes = entry.Dat.Lods[0].Meshes;

        // The pictures, tag by tag.
        var tags = new List<(string Name, AnimationRule Rule, List<Picture> Pictures)>();
        foreach ((CreatureAnimationKind kind, AnimationRule rule) in source.Rules.Animations.OrderBy(a => a.Key)) {
            MeshRecord? mesh = meshes.FirstOrDefault(m => m?.RuntimeFlagsIndex == rule.Slot);
            if (mesh?.MeshFaces == null || creature.SpriteKeys.Count <= rule.Bitmap) {
                continue;
            }
            string key = creature.SpriteKeys[rule.Bitmap];
            ImageSet set = source.Images(key, ownColours);
            string imageKey = ownColours && CreatureColorSet.ParseVariantKey(key).colorSet >= 0 ? key : CreatureColorSet.ParseVariantKey(key).baseStem;
            int[] octants = rule.Facings == FacingRule.Five ? new[] { 0, 1, 2, 3, 4 } : new[] { 0, 2, 4 };
            foreach (int octant in octants) {
                OriginalRun run = CreatureAnimationResolver.RunFor(source.Rules, kind, octant);
                string tag = $"{kind}_{octant}".ToLowerInvariant();
                var pictures = RunFaces(mesh.MeshFaces, run, set.Images.Count, $"Creature {id} {tag}")
                    .Select(f => {
                        BmImage image = set.Images[f.BitmapIndex];
                        (byte[] px, int w, int h) = OriginalPixels(image);
                        return new Picture(tag, rule, f, w, h, px, WorldPerOriginalPixel(f, entry, image), imageKey);
                    }).ToList();
                if (pictures.Count > 0) {
                    tags.Add((tag, rule, pictures));
                }
            }
        }
        if (tags.Count == 0) {
            throw new InvalidDataException($"Creature {creature.CreatureId} has no animation the rules know.");
        }

        // One canvas for every frame, each picture placed so its TBL anchor is the canvas's anchor point.
        List<Picture> all = tags.SelectMany(t => t.Pictures).ToList();
        int pivotX = all.Max(p => p.Face.AnchorX), pivotY = all.Max(p => p.Face.AnchorY);
        int canvasW = Math.Max(1, pivotX + Math.Max(0, all.Max(p => p.W - p.Face.AnchorX)));
        int canvasH = Math.Max(1, pivotY + Math.Max(0, all.Max(p => p.H - p.Face.AnchorY)));
        int sheetW = Gap + tags.Max(t => t.Pictures.Count) * (canvasW + Gap);
        int sheetH = Gap + tags.Count * (canvasH + Gap);

        var indices = new byte[sheetW * sheetH];
        var frames = new List<AsepriteFrame>();
        var frameTags = new List<AsepriteTag>();
        var keys = new List<AsepriteSliceKey>();
        var frameSizes = new List<(string Name, double Size)>();
        var refs = new List<(string Name, string Image, int X, int Y)>();
        var canvas = new SheetRect(0, 0, canvasW, canvasH);
        for (int row = 0; row < tags.Count; row++) {
            (string name, AnimationRule rule, List<Picture> pictures) = tags[row];
            frameTags.Add(new AsepriteTag(name, frames.Count, frames.Count + pictures.Count - 1, rule.Direction, TagData(rule.Duration)));
            for (int col = 0; col < pictures.Count; col++) {
                Picture p = pictures[col];
                int cellX = Gap + col * (canvasW + Gap), cellY = Gap + row * (canvasH + Gap);
                int left = cellX + pivotX - p.Face.AnchorX, top = cellY + pivotY - p.Face.AnchorY;
                if (byReference) {
                    refs.Add(($"{id} {frames.Count}", $"{p.Key}#{p.Face.BitmapIndex}", pivotX - p.Face.AnchorX, pivotY - p.Face.AnchorY));
                } else {
                    for (int y = 0; y < p.H; y++) {
                        Array.Copy(p.Pixels, y * p.W, indices, (top + y) * sheetW + left, p.W);
                    }
                }
                keys.Add(new AsepriteSliceKey(frames.Count, canvas, (pivotX, pivotY)));
                frameSizes.Add(($"{id} {frames.Count}", p.Size));
                frames.Add(new AsepriteFrame($"{id} {frames.Count}", new SheetRect(cellX, cellY, canvasW, canvasH), false,
                    canvas, new SheetSize(canvasW, canvasH), rule.Duration.Ms ?? rule.Duration.Min ?? rule.Duration.Max ?? 60));
            }
        }

        byte[] png;
        if (rgba) {
            var pixels = new byte[indices.Length * 4];
            for (int i = 0; i < indices.Length; i++) {
                (byte r, byte g, byte b) = source.Palette[indices[i]];
                (pixels[4 * i], pixels[4 * i + 1], pixels[4 * i + 2], pixels[4 * i + 3]) = (r, g, b, indices[i] == 0 ? (byte)0 : (byte)255);
            }
            png = PngEncoder.Rgba(sheetW, sheetH, pixels);
        } else {
            png = PngEncoder.Indexed(sheetW, sheetH, indices, source.Palette, new byte[] { 0 });
        }
        var sheet = new AsepriteSheet(frames, frameTags, new[] { new AsepriteSlice("anchor", keys) }, id + ".png", new SheetSize(sheetW, sheetH));
        File.WriteAllBytes(Path.Combine(dir, id + ".png"), png);
        File.WriteAllText(Path.Combine(dir, id + ".json"), AsepriteWriter.Write(sheet, rgba ? "RGBA8888" : "I8"));
        File.WriteAllText(Path.Combine(dir, "creature.json"), CreatureJson(PixelSize(source, entry, creature), frameSizes, refs,
            source.Rules.Animations.OrderBy(a => a.Key)
                .Where(a => tags.Count(t => t.Name.StartsWith(a.Key.ToString().ToLowerInvariant() + "_")) < (a.Value.Facings == FacingRule.Five ? 5 : 3))
                .Select(a => a.Key.ToString().ToLowerInvariant()).ToList()));
    }

    // {"Scale": 1, "PixelSize": median, "FrameSizes": {frame name: its face's own size}}: the original sizes each frame by
    // its own TBL SizeScale, 10-45% apart within one run, so one size per creature or per tag cannot reproduce it.
    private static string CreatureJson(double pixelSize, List<(string Name, double Size)> frameSizes,
        List<(string Name, string Image, int X, int Y)> refs, List<string> fallbacks) {
        var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true })) {
            w.WriteStartObject();
            w.WriteNumber("Scale", 1);
            w.WriteNumber("PixelSize", pixelSize);
            w.WriteStartObject("FrameSizes");
            foreach ((string name, double size) in frameSizes) {
                w.WriteNumber(name, size);
            }
            w.WriteEndObject();
            if (fallbacks.Count > 0) {
                w.WriteStartArray("Fallbacks");
                fallbacks.ForEach(w.WriteStringValue);
                w.WriteEndArray();
            }
            if (refs.Count > 0) {
                w.WriteStartObject("FromOriginal");
                foreach ((string name, string image, int x, int y) in refs) {
                    w.WriteStartObject(name);
                    w.WriteString("Image", image);
                    w.WriteStartArray("At");
                    w.WriteNumberValue(x);
                    w.WriteNumberValue(y);
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray()) + "\n";
    }

    private static double WorldPerOriginalPixel(SpriteBMeshFace f, ZoneTableEntry entry, BmImage image) =>
        SpriteBMeshFace.WorldPerOriginalPixel(SpriteBMeshFace.WorldExtentFor(f.SizeScale, entry.Dat.Extent), image.Width, image.Height);

    // {"random":[min,max],"first":ms}: what CreaturePackageReader turns back into the rule's re-rolled duration.
    private static string? TagData(AnimationDuration d) {
        var parts = new List<string>();
        if (d.Min.HasValue && d.Max.HasValue) {
            parts.Add($"\"random\":[{d.Min.Value},{d.Max.Value}]");
        }
        if (d.First.HasValue) {
            parts.Add($"\"first\":{d.First.Value}");
        }
        return parts.Count == 0 ? null : "{" + string.Join(",", parts) + "}";
    }

    /// <summary>The median world units per original pixel over every face of every mesh of the creature, each against
    /// its slot's bitmap set: the formula the game uses when a package has no <c>PixelSize</c>.</summary>
    private static double PixelSize(Source source, ZoneTableEntry entry, CreatureSprite creature) {
        var sizes = new List<double>();
        foreach (MeshRecord mesh in entry.Dat.Lods[0].Meshes) {
            int bitmap = CombatAnimSlot.BitmapOf(mesh?.RuntimeFlagsIndex ?? 0);
            if (mesh?.MeshFaces == null || creature.SpriteKeys.Count <= bitmap) {
                continue;
            }
            ImageSet set = source.Images(creature.SpriteKeys[bitmap], false);
            foreach (SpriteBMeshFace f in mesh.MeshFaces.OfType<SpriteBMeshFace>().Where(f => f.BitmapIndex < set.Images.Count)) {
                sizes.Add(WorldPerOriginalPixel(f, entry, set.Images[f.BitmapIndex]));
            }
        }
        return CreatureAnimationResolver.WorldPerSheetPixel(new CreaturePackage("median") { Scale = 1 }, sizes)
            ?? throw new InvalidDataException($"Creature {creature.CreatureId} has no frames to size it from.");
    }

    /// <summary>A BMX image's indices back at original (mode 13h) pixels, row-major: the extractor stores it at
    /// canonical size, 5 x 6 per original pixel, column-major when flagged.</summary>
    internal static (byte[] Pixels, int W, int H) OriginalPixels(BmImage image) {
        int w = image.Width / AspectCorrection.VgaScaleX, h = image.Height / AspectCorrection.VgaScaleY;
        bool columnMajor = image.Flags.HasFlag(ImageFlags.ReversedRowColumn);
        var px = new byte[w * h];
        for (int y = 0; y < h; y++) {
            for (int x = 0; x < w; x++) {
                int cx = x * AspectCorrection.VgaScaleX, cy = y * AspectCorrection.VgaScaleY;
                px[y * w + x] = image.BitMapData![columnMajor ? cx * image.Height + cy : cy * image.Width + cx];
            }
        }
        return (px, w, h);
    }

    /// <summary>What the export reads from the player's game files, loaded once.</summary>
    private sealed class Source {
        private readonly GeneralResourceProvider _provider;
        private readonly Dictionary<string, ImageSet> _sets = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, ZoneTableEntry> _entries = new();

        public Source(GeneralResourceProvider provider) {
            _provider = provider;
            Rules = CreatureAnimationRules.CreateShipped();
            using (Stream s = provider.GetResourceStream("COMBAT.TBL")) {
                foreach (ZoneTableEntry e in new ZoneTableExtractor().Extract("COMBAT.TBL", s).Entries) {
                    if (e.Dat?.Lods is { Count: > 0 }) {
                        _entries[e.Index] = e;
                    }
                }
            }
            using (Stream s = provider.GetResourceStream("BNAMES.DAT")) {
                Bitmaps = new BNamesExtractor().Extract("BNAMES.DAT", s);
            }
            using (Stream s = provider.GetResourceStream("Z01.PAL")) {
                Palette = new PaletteExtractor().Extract("Z01.PAL", s).Colors.Select(c => (c.R, c.G, c.B)).ToArray();
            }
        }

        public CreatureAnimationRules Rules { get; }
        public CreatureBitmaps Bitmaps { get; }

        /// <summary>Z01.PAL, the palette creature packages are checked against (6-bit → 8-bit as the palette extractor does).</summary>
        public (byte R, byte G, byte B)[] Palette { get; }

        public ZoneTableEntry? EntryFor(int creatureNumber) => _entries.TryGetValue(creatureNumber, out ZoneTableEntry? e) ? e : null;

        /// <summary>A sprite key's bitmap set: base colours, or recoloured by its colour set when <paramref name="ownColours"/>.</summary>
        public ImageSet Images(string key, bool ownColours) {
            (string stem, int colorSet) = CreatureColorSet.ParseVariantKey(key);
            string cacheKey = ownColours && colorSet >= 0 ? key : stem;
            if (!_sets.TryGetValue(cacheKey, out ImageSet? set)) {
                using (Stream s = _provider.GetResourceStream(stem + ".BMX")) {
                    set = new BitmapExtractor().Extract(stem + ".BMX", s);
                }
                if (cacheKey != stem) {
                    using Stream cs = _provider.GetResourceStream($"CS{colorSet}.DAT");
                    CreatureColorSet.Apply(set, CreatureColorSet.ReadLut(cs));
                }
                _sets[cacheKey] = set;
            }
            return set;
        }
    }
}
