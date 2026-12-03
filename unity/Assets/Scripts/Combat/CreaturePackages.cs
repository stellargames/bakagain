namespace BakAgain.Combat {
    using System;
    using System.Collections.Generic;
    using BakAgain.Core;
    using BakAgain.ResourceManagement;
    using BakAgain.ResourceManagement.Converters;
    using BakAgain.Utility;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using GameData.Resources.Creature;
    using GameData.Resources.Image;
    using GameData.Resources.Palette;
    using UnityEngine;
    using Color = UnityEngine.Color;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    /// <summary>
    /// Which creature package (TASK-1166, layer 2) replaces a creature, loaded through the resource system as
    /// <c>&lt;ID&gt;.CREATURE</c>: <c>Creatures/&lt;n&gt;/</c> for creature number n, else <c>Creatures/&lt;SET&gt;/</c> for every
    /// creature drawn from that set, else none (the original). Looked up once per creature number per game.
    /// </summary>
    public static class CreaturePackages {
        /// <summary>The palette an indexed sheet's PLTE must match to be drawn as palette indices. Every creature's
        /// original art is in Z01's colours (other zones differ in some creature pens, so the CURRENT zone cannot be
        /// the reference); <c>export-creature</c> writes Z01 as the PLTE.</summary>
        internal const string ReferencePaletteKey = "Z01.PAL";

        private static readonly ILogger Logger = LogManager.LoggerFactory.CreateLogger(nameof(CreaturePackages));
        // In-flight lookups are shared, so twins resolved at the same time load (and log) a package once.
        private static readonly Dictionary<int, UniTask<CreaturePackage>> ByCreature = new();
        private static readonly Dictionary<string, UniTask<CreaturePackage>> ByKey = new(StringComparer.OrdinalIgnoreCase);
        // Per loaded package: drawn as palette indices (true) or in full colour (false); decided once, at load.
        private static readonly Dictionary<CreaturePackage, bool> AsIndices = new();
        private static UniTask<CreatureBitmaps>? _bitmaps;
        private static UniTask<PaletteResource>? _reference;

        /// <summary>The package that draws <paramref name="creatureNumber"/>, or null to draw the original.</summary>
        public static UniTask<CreaturePackage> FindAsync(int creatureNumber, IResourceProviderService provider, object owner) {
            if (!ByCreature.TryGetValue(creatureNumber, out UniTask<CreaturePackage> lookup)) {
                lookup = Shared(() => FindUncachedAsync(creatureNumber, provider, owner));
                ByCreature[creatureNumber] = lookup;
            }
            return lookup;
        }

        private static async UniTask<CreaturePackage> FindUncachedAsync(int creatureNumber, IResourceProviderService provider, object owner) {
            CreaturePackage package = await LoadAsync(creatureNumber.ToString(), provider, owner);
            if (package != null) {
                return package;
            }
            _bitmaps ??= Shared(() => provider.LoadAssetAsync<CreatureBitmaps>("BNAMES.DAT", owner));
            string set = SetOf(await _bitmaps.Value, creatureNumber);
            return set == null ? null : await LoadAsync(set, provider, owner);
        }

        // A task any number of callers may await, also while it runs (a Preserve()d UniTask allows only one
        // awaiter until it completes).
        private static UniTask<T> Shared<T>(Func<UniTask<T>> start) {
            var source = new UniTaskCompletionSource<T>();
            RunInto(start, source).Forget();
            return source.Task;
        }

        private static async UniTaskVoid RunInto<T>(Func<UniTask<T>> start, UniTaskCompletionSource<T> source) {
            try {
                source.TrySetResult(await start());
            } catch (Exception e) {
                source.TrySetException(e);
            }
        }

        /// <summary>Forget every lookup, so the next game reads the packages again (<see cref="ModLayers.Reset"/>).</summary>
        internal static void Forget() {
            ByCreature.Clear();
            ByKey.Clear();
            AsIndices.Clear();
            _bitmaps = null;
            _reference = null;
            World.Encounters.EncounterActorSpriteBuilder.ForgetPackageNotes();
        }

        /// <summary>
        /// Whether <paramref name="package"/>'s sheet is drawn as palette indices, through the zone palette, colour
        /// set and hit colours like the originals; else in full colour from its PNG. Decided when it was loaded.
        /// </summary>
        public static bool DrawsAsIndices(CreaturePackage package) =>
            package != null && AsIndices.TryGetValue(package, out bool indices) && indices;

        /// <summary>
        /// The drawing set of a creature: its first sprite key without the colour-set suffix and the bitmap digit
        /// (<c>GNT1_CS4</c> is <c>GNT</c>); null when BNAMES does not know the creature.
        /// </summary>
        internal static string SetOf(CreatureBitmaps bitmaps, int creatureNumber) {
            if (bitmaps?.Creatures == null) {
                return null;
            }
            foreach (CreatureSprite c in bitmaps.Creatures) {
                if (c.CreatureId == creatureNumber && c.SpriteKeys is { Count: > 0 }) {
                    string stem = ResourceExtraction.Imaging.CreatureColorSet.ParseVariantKey(c.SpriteKeys[0]).baseStem;
                    return stem.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
                }
            }
            return null;
        }

        // One load (and one set of log lines) per package, however many creatures it draws.
        private static UniTask<CreaturePackage> LoadAsync(string id, IResourceProviderService provider, object owner) {
            string key = id + OverrideResourceLocator.CreatureExtension;
            if (!ByKey.TryGetValue(key, out UniTask<CreaturePackage> load)) {
                load = Shared(() => LoadUncachedAsync(key, provider, owner));
                ByKey[key] = load;
            }
            return load;
        }

        private static async UniTask<CreaturePackage> LoadUncachedAsync(string key, IResourceProviderService provider, object owner) {
            CreaturePackage package = await provider.LoadAssetAsync<CreaturePackage>(key, owner);
            if (package == null) {
                return null;
            }
            foreach (string warning in package.Warnings) {
                Logger.LogWarning("{Warning}", warning);
            }
            if (package.FromOriginal.Count > 0) {
                package = await ComposeAsync(package, provider, owner);
                if (package == null) {
                    return null;
                }
            }
            string why = $"it is not indexed with the game palette ({ReferencePaletteKey})";
            if (package.IndexedSheet != null) {
                _reference ??= Shared(() => provider.LoadAssetAsync<PaletteResource>(ReferencePaletteKey, owner));
                if (UsesGamePalette(package.IndexedSheet, await _reference.Value)) {
                    why = PenZeroAloneTransparent(package.IndexedSheet) ? null
                        : "its tRNS makes other than pen 0 alone transparent, and drawn as game pens only pen 0 is";
                }
            }
            if (why != null && package.FromOriginal.Count > 0) {
                // Drawn in full colour the referenced frames' game pens would show through the PNG's own colours.
                Logger.LogError("Creature package '{Id}': {Why}; its FromOriginal frames need the game palette, so the original is drawn.",
                    package.Id, why);
                return null;
            }
            AsIndices[package] = why == null;
            if (why != null) {
                Logger.LogWarning("Creature sheet '{Id}' is drawn in full colour: {Why}, so it keeps its own colours (no colour set, and in Classic no hit flash).",
                    package.Id, why);
            }
            return package;
        }

        /// <summary>
        /// The package with its <see cref="CreaturePackage.FromOriginal"/> frames filled from the player's own BMX sets
        /// (through their colour sets), or null (logged) when a reference cannot be filled: the original is drawn.
        /// </summary>
        private static async UniTask<CreaturePackage> ComposeAsync(CreaturePackage package, IResourceProviderService provider, object owner) {
            var sets = new Dictionary<string, ImageSet>(StringComparer.OrdinalIgnoreCase);
            var luts = new Dictionary<int, byte[]>();
            foreach (OriginalFrameRef r in package.FromOriginal.Values) {
                (string stem, int cs) = ResourceExtraction.Imaging.CreatureColorSet.ParseVariantKey(r.SpriteKey);
                if (!sets.ContainsKey(stem)) {
                    sets[stem] = await provider.LoadAssetAsync<ImageSet>($"{stem}.BMX", owner);
                }
                if (cs >= 0 && !luts.ContainsKey(cs)) {
                    luts[cs] = (await provider.LoadAssetAsync<ColorRemapTable>($"CS{cs}.DAT", owner))?.Lut;
                }
            }
            try {
                return package.WithIndexedSheet(ResourceExtraction.Aseprite.CreaturePackageComposer.Compose(package,
                    stem => sets.TryGetValue(stem, out ImageSet set) ? set : null,
                    cs => luts.TryGetValue(cs, out byte[] lut) ? lut : null));
            } catch (System.IO.InvalidDataException e) {
                Logger.LogError("Creature package '{Id}': {Message}", package.Id, e.Message);
                return null;
            }
        }

        /// <summary>
        /// Whether <paramref name="sheet"/>'s PLTE has <paramref name="game"/>'s colour at every pen the sheet uses
        /// (pen 0, transparent, excepted). False without a game palette.
        /// </summary>
        internal static bool UsesGamePalette(PackageIndexedSheet sheet, PaletteResource game) {
            if (sheet == null || game?.Colors == null) {
                return false;
            }
            var checkedPens = new bool[256];
            foreach (byte pen in sheet.Indices) {
                if (pen == 0 || checkedPens[pen]) {
                    continue;
                }
                checkedPens[pen] = true;
                if (pen >= sheet.Palette.Length || pen >= game.Colors.Length) {
                    return false;
                }
                GameData.Resources.Palette.Color want = game.Colors[pen];
                (byte r, byte g, byte b) = sheet.Palette[pen];
                if (want.R != r || want.G != g || want.B != b) {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Whether the sheet's tRNS (when it has one) agrees with drawing it as game pens: every pen the sheet uses is
        /// transparent if pen 0 and opaque otherwise. Without a tRNS, true.
        /// </summary>
        internal static bool PenZeroAloneTransparent(PackageIndexedSheet sheet) {
            if (sheet.Alpha == null) {
                return true;
            }
            var checkedPens = new bool[256];
            foreach (byte pen in sheet.Indices) {
                if (checkedPens[pen]) {
                    continue;
                }
                checkedPens[pen] = true;
                byte alpha = pen < sheet.Alpha.Length ? sheet.Alpha[pen] : (byte)255;
                if (alpha != (pen == 0 ? 0 : 255)) {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// The sheet as a texture: through <paramref name="drawPalette"/> (the zone palette as the creature's colour set
        /// and hit colour leave it, pen 0 transparent) when given, else in full colour from the PNG. Point-sampled like the originals; a sheet drawn finer than the original (<c>Scale</c> &gt; 1)
        /// is drawn smaller than its pixels, so it is mipmapped and trilinear like an HD frame (<c>HdFrames</c>).
        /// <paramref name="crop"/> takes that rect of an indexed sheet only.
        /// </summary>
        public static Texture2D SheetTexture(CreaturePackage package, Color[] drawPalette, SheetRect? crop = null) {
            bool smooth = package.Scale > 1f;
            Texture2D texture;
            if (drawPalette != null && package.IndexedSheet is { } sheet) {
                var image = new BmImage(package.Id) { Width = sheet.Width, Height = sheet.Height, BitMapData = sheet.Indices };
                if (crop is { } c) {
                    // One frame of the sheet (a Classic hit colour): the reader keeps every frame on the sheet.
                    var indices = new byte[c.W * c.H];
                    for (int y = 0; y < c.H; y++) {
                        System.Array.Copy(sheet.Indices, (c.Y + y) * sheet.Width + c.X, indices, y * c.W, c.W);
                    }
                    image = new BmImage(package.Id) { Width = c.W, Height = c.H, BitMapData = indices };
                }
                texture = image.ToTexture2D(drawPalette, transparentIndex0: true);
                if (smooth) {
                    // The same pixels with a mip chain.
                    var mipped = new Texture2D(texture.width, texture.height, texture.format, mipChain: true);
                    mipped.GetPixelData<byte>(0).CopyFrom(texture.GetPixelData<byte>(0));
                    UnityObjectUtil.Destroy(texture);
                    texture = mipped;
                }
            } else {
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: smooth);
                if (package.SheetPng == null || !texture.LoadImage(package.SheetPng)) {
                    UnityObjectUtil.Destroy(texture);
                    return null;
                }
            }
            texture.name = package.Id;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = smooth ? FilterMode.Trilinear : FilterMode.Point;
            // The sprite shader divides by alpha, so every sheet is premultiplied. A finer one is drawn smoothed, as an
            // HD frame is: same mips, same cutoff.
            if (smooth) World.Rendering.HdFrames.Smooth(texture);
            else World.Rendering.PremultipliedAlpha.Apply(texture);
            texture.Apply(updateMipmaps: false);
            return texture;
        }
    }
}
