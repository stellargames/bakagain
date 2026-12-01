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
    using UnityEngine;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    /// <summary>
    /// Which creature package (TASK-1166, layer 2) replaces a creature, loaded through the resource system as
    /// <c>&lt;ID&gt;.CREATURE</c>: <c>Creatures/&lt;n&gt;/</c> for creature number n, else <c>Creatures/&lt;SET&gt;/</c> for every
    /// creature drawn from that set, else none (the original). Looked up once per creature number per game.
    /// </summary>
    public static class CreaturePackages {
        private static readonly ILogger Logger = LogManager.LoggerFactory.CreateLogger(nameof(CreaturePackages));
        private static readonly Dictionary<int, CreaturePackage> ByCreature = new();
        private static readonly Dictionary<string, CreaturePackage> ByKey = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> FullColourLogged = new(StringComparer.OrdinalIgnoreCase);
        private static CreatureBitmaps _bitmaps;

        /// <summary>The package that draws <paramref name="creatureNumber"/>, or null to draw the original.</summary>
        public static async UniTask<CreaturePackage> FindAsync(int creatureNumber, IResourceProviderService provider, object owner) {
            if (ByCreature.TryGetValue(creatureNumber, out CreaturePackage known)) {
                return known;
            }
            CreaturePackage package = await LoadAsync(creatureNumber.ToString(), provider, owner);
            if (package == null) {
                _bitmaps ??= await provider.LoadAssetAsync<CreatureBitmaps>("BNAMES.DAT", owner);
                string set = SetOf(_bitmaps, creatureNumber);
                package = set == null ? null : await LoadAsync(set, provider, owner);
            }
            ByCreature[creatureNumber] = package;
            return package;
        }

        /// <summary>Forget every lookup, so the next game reads the packages again (<see cref="ModLayers.Reset"/>).</summary>
        internal static void Forget() {
            ByCreature.Clear();
            ByKey.Clear();
            FullColourLogged.Clear();
            _bitmaps = null;
        }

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
        private static async UniTask<CreaturePackage> LoadAsync(string id, IResourceProviderService provider, object owner) {
            string key = id + OverrideResourceLocator.CreatureExtension;
            if (ByKey.TryGetValue(key, out CreaturePackage known)) {
                return known;
            }
            CreaturePackage package = await provider.LoadAssetAsync<CreaturePackage>(key, owner);
            ByKey[key] = package;
            foreach (string warning in package?.Warnings ?? (IReadOnlyList<string>)Array.Empty<string>()) {
                Logger.LogWarning("{Warning}", warning);
            }
            return package;
        }

        /// <summary>
        /// Whether <paramref name="package"/>'s sheet is drawn through the game's palette: indexed, with the
        /// <paramref name="zonePalette"/>'s colour at every pen it uses (pen 0, transparent, excepted). Else it is
        /// drawn in full colour from its PNG.
        /// </summary>
        public static bool UsesGamePalette(CreaturePackage package, Color[] zonePalette) {
            PackageIndexedSheet sheet = package.IndexedSheet;
            if (sheet == null || zonePalette == null) {
                return false;
            }
            var checkedPens = new bool[256];
            foreach (byte pen in sheet.Indices) {
                if (pen == 0 || checkedPens[pen]) {
                    continue;
                }
                checkedPens[pen] = true;
                if (pen >= sheet.Palette.Length || pen >= zonePalette.Length) {
                    return false;
                }
                Color32 game = zonePalette[pen];
                (byte r, byte g, byte b) = sheet.Palette[pen];
                if (game.r != r || game.g != g || game.b != b) {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// The sheet as a texture: through <paramref name="drawPalette"/> (the zone palette as the creature's colour set
        /// and hit colour leave it, pen 0 transparent) when given, else in full colour from the PNG with one log line
        /// per package. Point-sampled like the originals; a sheet drawn finer than the original (<c>Scale</c> &gt; 1)
        /// is drawn smaller than its pixels, so it is mipmapped and trilinear like an HD frame (<c>HdFrames</c>).
        /// </summary>
        public static Texture2D SheetTexture(CreaturePackage package, Color[] drawPalette) {
            Texture2D texture;
            if (drawPalette != null && package.IndexedSheet is { } sheet) {
                var image = new BmImage(package.Id) { Width = sheet.Width, Height = sheet.Height, BitMapData = sheet.Indices };
                texture = image.ToTexture2D(drawPalette, transparentIndex0: true);
            } else {
                if (FullColourLogged.Add(package.Id)) {
                    Logger.LogWarning("Creature sheet '{Id}' is drawn in full colour: it is not indexed with the game palette, so it keeps its own colours (no colour set, no hit colour).",
                        package.Id);
                }
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                if (package.SheetPng == null || !texture.LoadImage(package.SheetPng)) {
                    UnityObjectUtil.Destroy(texture);
                    return null;
                }
            }
            texture.name = package.Id;
            if (package.Scale <= 1f) {
                return texture;
            }
            var smooth = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, mipChain: true) {
                filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, name = package.Id,
            };
            smooth.SetPixels32(texture.GetPixels32());
            smooth.Apply(updateMipmaps: true);
            UnityObjectUtil.Destroy(texture);
            return smooth;
        }
    }
}
