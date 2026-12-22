namespace BakAgain.ResourceManagement {
    using BakAgain.Core;
    using BakAgain.ResourceManagement.Models;
    using BakAgain.Utility;
    using GameData.Resources.Animation.FrameCommands;
    using GameData.Resources.Dialog;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Serialization;
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using UnityEngine;
    using UnityEngine.ResourceManagement.ResourceLocations;
    using UnityEngine.ResourceManagement.ResourceProviders;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    public class OverrideResourceProvider : ResourceProviderBase {
        private static readonly ILogger Logger = LogManager.LoggerFactory.CreateLogger<OverrideResourceProvider>();
        private static readonly JsonSerializerSettings JsonSettings = new() {
            TypeNameHandling = TypeNameHandling.Auto,
            SerializationBinder = new FrameCommandSerializationBinder(),
            // A creature animation duration is a number or an object, like the shipped file (TASK-1166).
            Converters = { new AnimationDurationNewtonsoftConverter() }
        };

        /// <summary>
        /// Resource types whose shipped content is synthesized in code rather than read from the
        /// archive, AND whose type defaults are not the shipped values. An override document for
        /// one of these is merged onto a fresh shipped baseline instead of being deserialized
        /// standalone — see <see cref="OverrideJsonMerge"/> for why that is not optional.
        ///
        /// <para>Most resources need no entry here. A resource read from the archive has no
        /// in-code baseline to merge onto in the first place, and a resource whose type defaults
        /// ARE its shipped values (CreditsLayout, whose geometry is baked in as property
        /// initialisers) already survives a partial document unaided.</para>
        /// </summary>
        private static readonly Dictionary<Type, Func<string, object>> ShippedBaselines =
            new Dictionary<Type, Func<string, object>> {
                {typeof(DialogStyleTable), id => ShippedDialogStyleTable(id)},
                // A mod writes only the timing it changes (TASK-1166); CreatureAnimations checks the result.
                {typeof(GameData.Resources.Animation.CreatureAnimationRules),
                    id => GameData.Resources.Animation.CreatureAnimationRules.CreateShipped(id)}
            };

        /// <summary>
        /// The resource types the merge-onto-baseline path (<see cref="OverrideJsonMerge"/>) can
        /// reach — i.e. the keys of <see cref="ShippedBaselines"/>, exposed read-only for tests that
        /// police the whole family rather than one type by name (see
        /// <c>DialogStyleTableOverrideTests.EveryMergeBaselineResource_HasNoUnfencedNoSetterProperties</c>).
        /// A type added to <see cref="ShippedBaselines"/> is automatically in scope for that check —
        /// nothing here needs updating when a new resource joins the merge path.
        /// </summary>
        internal static IReadOnlyCollection<Type> ShippedBaselineTypes => ShippedBaselines.Keys;

        /// <summary>
        /// The shipped dialog style table, identical to the one <c>BakResourceProvider</c> hands
        /// out when nothing is overridden — <b>design frame included</b>. <b>The single Unity-side
        /// factory for a shipped table</b>: the merge baseline above and
        /// <c>DialogResourceLoader</c>'s load-failure fallback both come through here, so there is
        /// one place that knows a shipped table has to be stamped and one place a fourth caller
        /// has to find.
        ///
        /// <para><c>DialogStyleTable.CreateShipped</c> deliberately does not stamp
        /// <c>Frame</c>: the canonical dimensions are derived from <c>AspectCorrection</c>, which
        /// lives in ResourceExtraction, so GameData cannot state them without becoming a second
        /// source of truth for the same numbers. Every path that produces a shipped table
        /// therefore runs it through <c>CanonicalSpace.Apply</c>, and the merge baseline is one of
        /// those paths: without this, an override document that never mentions <c>Frame</c> would
        /// merge onto a 0x0 frame and the dialog stage would silently collapse to
        /// <c>CanonicalStage</c>'s warn-and-fall-back path.</para>
        ///
        /// <para>It also keeps the <c>ResourceExtraction</c> reference on this side of the
        /// ResourceManagement boundary. <c>DialogResourceLoader</c> is a UI class, and no other
        /// file under <c>Assets/Scripts/UI/</c> reaches into the extraction layer; calling this
        /// instead of stamping for itself is what keeps that true.</para>
        /// </summary>
        internal static DialogStyleTable ShippedDialogStyleTable(string id = DialogStyleTable.ResourceId) {
            DialogStyleTable table = DialogStyleTable.CreateShipped(id);
            ResourceExtraction.Imaging.CanonicalSpace.Apply(table);
            return table;
        }

        /// <summary>
        /// Read an override document from disk and turn it into the requested resource — the
        /// exact step <see cref="Provide"/> performs for every non-image override, factored out
        /// so a test can drive it with a real path from
        /// <see cref="OverrideResourceLocator"/> instead of having to fabricate a
        /// <c>ProvideHandle</c>.
        /// </summary>
        internal static object LoadOverrideObject(string path, Type resourceType, string resourceId) {
            // A built-in asset's replacement (OverrideResourceLocator's path-style keys): a font file,
            // or a binary file such as a sound bank, served as its bytes.
            if (resourceType == typeof(Font)) {
                return new Font(path); // a name with a directory in it makes Unity load the font from that file
            }
            if (resourceType == typeof(TextAsset) && !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) {
                return new TextAsset(File.ReadAllBytes(path)) { name = resourceId };
            }

            if (resourceType == typeof(TextAsset)) {
                // Served as the file's raw text, not run through JsonConvert like every other
                // branch here: the consumer (UiStringLoader, for uistrings.json) parses the
                // document itself. That's not a style choice — nothing on this path COULD
                // populate a TextAsset by deserializing into it (TextAsset.text has no public
                // setter, only the string constructor used below), and the document a mod author
                // writes is a flat key/value string map, not a serialized TextAsset to begin
                // with. Registering the catalog type in ShippedBaselines instead is also not an
                // option: UiStringCatalog is deliberately immutable (private constructor,
                // read-only Entries), so it can't be the target of a property-by-property merge
                // either — see EveryMergeBaselineResource_HasNoUnfencedNoSetterProperties, which
                // polices exactly that family for get-only properties a merge can't reach.
                return new TextAsset(File.ReadAllText(path)) { name = resourceId };
            }

            if (resourceType == typeof(GameData.Resources.Animation.CreaturePackage)) {
                return LoadCreaturePackage(path, resourceId);
            }

            // STARTUP.GAM: a mod names only what it changes, merged onto the player's own file (TASK-1121).
            if (resourceType == typeof(GameData.Resources.Data.SaveGame)
                && string.Equals(resourceId, "STARTUP.GAM", StringComparison.OrdinalIgnoreCase)
                && ShippedStartup() is { } startup) {
                return MergeLayers(resourceId, resourceType, path, startup, StartupOverlay.MergeContainersByLocation);
            }

            if (ShippedBaselines.TryGetValue(resourceType, out Func<string, object> createBaseline)) {
                return MergeLayers(resourceId, resourceType, path, createBaseline(resourceId), null);
            }

            object loaded = JsonConvert.DeserializeObject(File.ReadAllText(path), resourceType, JsonSettings);
            // A mod's DDX JSON carries the same tags as the extracted one (TASK-774).
            if (loaded is GameData.Resources.Dialog.Dialog modDialog) {
                GameData.Resources.Dialog.DialogTextRuns.ToRuntime(modDialog);
            }
            return loaded;
        }

        /// <summary>Every layer's document merged onto <paramref name="baseline"/>, bottom-up (mod system spec 4.4), so
        /// two mods changing different fields of one table both take effect.</summary>
        private static object MergeLayers(string resourceId, Type resourceType, string path, object baseline,
            Action<Newtonsoft.Json.Linq.JObject, Newtonsoft.Json.Linq.JObject> keyedMerge) {
            IReadOnlyList<string> layers =
                OverrideResourceLocator.TryMapKey(resourceId, resourceType, out string directory, out IReadOnlyList<string> filenames)
                    ? OverrideResourceLocator.FindAll(directory, filenames[0])
                    : Array.Empty<string>();
            object merged = baseline;
            foreach (string layer in layers.Count > 0 ? layers : new[] { path }) {
                // A broken document from one mod costs only that layer, not the table.
                try {
                    merged = OverrideJsonMerge.OntoBaseline(
                        File.ReadAllText(layer), merged, resourceType, JsonSettings,
                        resourceType == typeof(GameData.Resources.Animation.CreatureAnimationRules)
                            ? CreatureAnimationOverlay.Normalise
                            : null,
                        keyedMerge);
                } catch (Exception e) {
                    Logger.LogError("Override {Path} skipped: {Reason}", layer, e.Message);
                }
            }
            return merged;
        }

        /// <summary>The player's own STARTUP.GAM, the baseline a mod's STARTUP.json merges onto; null without one.</summary>
        private static GameData.Resources.Data.SaveGame ShippedStartup() {
            string file = GameData.Setup.GameFolder.Find(BakResourceSettings.GamePath, "STARTUP.GAM");
            if (file == null) return null;
            try {
                using FileStream stream = File.OpenRead(file);
                return new ResourceExtraction.Extractors.SaveGameExtractor().Extract("STARTUP.GAM", stream);
            } catch (Exception e) {
                // The mod's file is then read whole, as before TASK-1121: a mod never stops the game.
                Logger.LogError("STARTUP.GAM {File} could not be read to merge a mod onto: {Reason}", file, e.Message);
                return null;
            }
        }

        /// <summary>
        /// The creature package in the folder of <paramref name="creatureJsonPath"/> (TASK-1166): <c>creature.json</c>,
        /// exactly one other <c>*.json</c> (the Aseprite sheet document) and the PNG its <c>meta.image</c> names, else
        /// the folder's only PNG. Null, with one error naming the folder, when the package is broken: the creature
        /// then draws as the original, and a mod never stops the game.
        /// </summary>
        internal static GameData.Resources.Animation.CreaturePackage LoadCreaturePackage(string creatureJsonPath, string resourceId) {
            string folder = Path.GetDirectoryName(creatureJsonPath);
            try {
                var sheets = new List<string>();
                foreach (string json in Directory.GetFiles(folder, "*.json")) {
                    if (!string.Equals(json, creatureJsonPath, StringComparison.OrdinalIgnoreCase)) {
                        sheets.Add(json);
                    }
                }
                if (sheets.Count != 1) {
                    throw new InvalidDataException($"it needs exactly one Aseprite sheet .json beside creature.json, found {sheets.Count}");
                }
                string sheetJson = File.ReadAllText(sheets[0]);
                byte[] png = File.ReadAllBytes(SheetImage(folder, ResourceExtraction.Aseprite.AsepriteReader.Read(sheetJson).Image));
                return ResourceExtraction.Aseprite.CreaturePackageReader.Read(
                    Path.GetFileNameWithoutExtension(resourceId), File.ReadAllText(creatureJsonPath), sheetJson,
                    ResourceExtraction.Imaging.IndexedPng.TryRead(png, out ResourceExtraction.Imaging.IndexedImage indexed) ? indexed : null,
                    png);
            } catch (Exception e) {
                Logger.LogError("Creature package folder {Folder} not loaded, the creature draws as the original: {Reason}", folder, e.Message);
                return null;
            }
        }

        // The sheet's meta.image (Aseprite may write a path; the file is beside the JSON), else the folder's only PNG.
        private static string SheetImage(string folder, string image) {
            string named = string.IsNullOrEmpty(image) ? null : Path.Combine(folder, Path.GetFileName(image.Replace('\\', '/')));
            if (named != null && File.Exists(named)) {
                return named;
            }
            string[] pngs = Directory.GetFiles(folder, "*.png");
            return pngs.Length == 1 ? pngs[0]
                : throw new InvalidDataException($"the sheet image '{image}' is not there and the folder has {pngs.Length} PNGs, not one");
        }

        public OverrideResourceProvider() {
            m_ProviderId = nameof(OverrideResourceProvider);
        }

        /// <inheritdoc />
        public override void Provide(ProvideHandle provideHandle) {
            try {
                InternalOp.Start(provideHandle);
            } catch (Exception e) {
                FallBack(provideHandle, e);
            }
        }

        private static void CompleteOrFallBack(ProvideHandle provideHandle, object result, string what) {
            if (result != null) {
                provideHandle.Complete(result, true, null);
            } else {
                FallBack(provideHandle, new Exception($"{what} failed to load for location {provideHandle.Location.PrimaryKey}."));
            }
        }

        /// <summary>The original assets served in place of a broken override, by asset, so Release
        /// hands each back to its own provider instead of destroying it. A list: two fallbacks can
        /// resolve to the same cached original.</summary>
        private static readonly Dictionary<object, List<UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle>> Fallbacks = new();

        /// <summary>
        /// A broken override (a truncated PNG, a malformed sidecar or .json) serves the game's own asset
        /// for the key, not nothing (TASK-1208): the override locator claims a key before the archive's,
        /// so without this a mod typo blanked a background, sprite or dialog.
        /// </summary>
        private static void FallBack(ProvideHandle provideHandle, Exception reason) {
            IResourceLocation location = provideHandle.Location;
            IResourceLocation original = null;
            foreach (UnityEngine.AddressableAssets.ResourceLocators.IResourceLocator locator in UnityEngine.AddressableAssets.Addressables.ResourceLocators) {
                if (locator is BakResourceLocator
                    && locator.Locate(location.PrimaryKey, location.ResourceType, out IList<IResourceLocation> found)
                    && found.Count > 0) {
                    original = found[0];
                    break;
                }
            }
            if (original == null) {
                provideHandle.Complete<object>(null, false, reason);
                return;
            }
            Logger.LogWarning("Override {Key} could not be loaded ({Reason}); the original is used.",
                location.PrimaryKey, reason.Message);
            var inner = (UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle)ProvideTypedMethod
                .MakeGenericMethod(location.ResourceType)
                .Invoke(null, new object[] { provideHandle.ResourceManager, original });
            inner.Completed += op => {
                if (op.Status == UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded && op.Result != null) {
                    if (!Fallbacks.TryGetValue(op.Result, out var handles)) {
                        Fallbacks[op.Result] = handles = new List<UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle>();
                    }
                    handles.Add(op);
                    provideHandle.Complete(op.Result, true, null);
                } else {
                    provideHandle.Complete<object>(null, false, reason);
                }
            };
        }

        private static readonly System.Reflection.MethodInfo ProvideTypedMethod =
            typeof(OverrideResourceProvider).GetMethod(nameof(ProvideTyped),
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        private static UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle ProvideTyped<T>(
            UnityEngine.ResourceManagement.ResourceManager manager, IResourceLocation location) =>
            manager.ProvideResource<T>(location);

        /// <summary>
        /// Destroys the textures, text assets and fonts this provider created when Addressables releases
        /// the asset. Every <see cref="Provide"/> allocates a fresh one (no caching or aliasing), so
        /// destroying on release is safe and stops overrides (a 31 MB sound bank among them) from
        /// accumulating in native memory.
        /// </summary>
        public override void Release(IResourceLocation location, object asset) {
            if (asset != null && Fallbacks.TryGetValue(asset, out var handles)) {
                UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle original = handles[^1];
                handles.RemoveAt(handles.Count - 1);
                if (handles.Count == 0) {
                    Fallbacks.Remove(asset);
                }
                if (original.IsValid()) {
                    original.Release();
                }
                return;
            }
            switch (asset) {
                case IndexedTexture indexedTexture:
                    UnityObjectUtil.Destroy(indexedTexture.DirectTexture);
                    UnityObjectUtil.Destroy(indexedTexture.LoopSheet);
                    indexedTexture.Dispose();
                    break;
                case Sprite sprite:
                    Texture2D spriteTexture = sprite.texture;
                    UnityObjectUtil.Destroy(sprite);
                    UnityObjectUtil.Destroy(spriteTexture);
                    break;
                case Texture2D texture:
                    UnityObjectUtil.Destroy(texture);
                    break;
                case TextAsset text:
                    UnityObjectUtil.Destroy(text);
                    break;
                case Font font:
                    UnityObjectUtil.Destroy(font);
                    break;
            }
        }

        private static void LoadTexture(ProvideHandle provideHandle) {
            Texture2D texture = LoadTextureInternal(provideHandle);

            CompleteOrFallBack(provideHandle, texture, "Texture");
        }

        private static void LoadIndexedTexture(ProvideHandle provideHandle) {
            // The cutscene buffers hold raw palette values (CutsceneState: RenderTextureReadWrite.Linear),
            // so the picture must be read raw too, or it is converted once and drawn much too dark.
            string path = provideHandle.ResourceManager.TransformInternalId(provideHandle.Location);
            Texture2D texture = LoadTextureInternal(provideHandle, SidecarDisplayWidth(path), linear: true);
            Vector2 scale = LoadScaleInternal(provideHandle);
            var image = texture ? new IndexedTexture(texture, scale) : null;
            if (image != null) {
                LoadLoops(image, path);
            }

            CompleteOrFallBack(provideHandle, image, "Texture");
        }

        /// <summary>Whether a mod gives the picture of this key moving parts. Only reads its sidecar.</summary>
        internal static bool Moves(string key) =>
            OverrideResourceLocator.TryMapKey(key, typeof(IndexedTexture), out string directory, out IReadOnlyList<string> filenames)
            && OverrideResourceLocator.FindAll(directory, filenames.ToArray()).LastOrDefault() is { } path
            && ReadMetaData(path)?.Loops is { Length: > 0 };

        /// <summary>
        /// The moving parts of a picture: <c>Loops</c> in its sidecar, their frames in <c>&lt;i&gt;.loop.png|jpg</c>
        /// beside it. All must fit, or the picture stays still.
        /// </summary>
        internal static void LoadLoops(IndexedTexture image, string path) {
            if (ReadMetaData(path)?.Loops is not { Length: > 0 } loops) {
                return;
            }
            string sheetPath = new[] { ".loop.png", ".loop.jpg" }.Select(e => Path.ChangeExtension(path, e)).FirstOrDefault(File.Exists);
            Texture2D sheet = sheetPath == null ? null : DecodeOverride(Path.GetFileName(sheetPath), File.ReadAllBytes(sheetPath), 0f, linear: true);
            if (sheet && loops.All(l => Fits(l, image, sheet))) {
                image.SetLoops(sheet, loops);
                return;
            }
            UnityObjectUtil.Destroy(sheet);
            Logger.LogWarning("The loops of {Path} are not played: its .loop.png or .loop.jpg is missing or unreadable, or a box does not fit.", path);
        }

        /// <summary>Whether all frames of a loop are on its sheet, and its box is inside the picture in every one of them.</summary>
        private static bool Fits(PictureLoop loop, IndexedTexture image, Texture2D sheet) {
            if (loop.SheetY < 0 || loop.Width <= 0 || loop.Height <= 0 || loop.Frames <= 0 || !(loop.Fps > 0) || !(loop.Pause >= 0)
                || loop.Width > Math.Min(image.Width, sheet.width) || loop.Height > image.Height
                || (long)(sheet.width / loop.Width) * ((sheet.height - loop.SheetY) / loop.Height) < loop.Frames
                || loop.Path != null && loop.Path.Length != 2 * loop.Frames) {
                return false;
            }
            var room = new RectInt(0, 0, image.Width - loop.Width + 1, image.Height - loop.Height + 1);
            return Enumerable.Range(0, loop.Frames).All(f => room.Contains(loop.PlaceOf(f)));
        }

        private static Vector2 LoadScaleInternal(ProvideHandle provideHandle) {
            string path = provideHandle.ResourceManager.TransformInternalId(provideHandle.Location);

            return ReadMetaData(path) is { } metaData
                ? new Vector2((float)metaData.ScaleX, (float)metaData.ScaleY)
                : Vector2.one;
        }

        /// <summary>
        /// An override image's texture. Art drawn at its pixel size is point-sampled like the game's own;
        /// a sharper image, wider than the <paramref name="displayWidth"/> its sidecar gives, is drawn
        /// SMALLER than its pixels, so it is mipmapped and trilinear, or its edges alias (enhanced-icons
        /// mod). Every image the extractor writes has a sidecar, so having one is not enough: a same-size
        /// edit stays sharp. Null when <see cref="DecodeInto"/> fails.
        /// </summary>
        internal static Texture2D DecodeOverride(string key, byte[] bytes, float displayWidth, bool linear = false, byte[] mask = null) {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false, linear) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = key };
            if (!DecodeInto(texture, bytes, mask)) {
                UnityObjectUtil.Destroy(texture);
                return null;
            }
            if (displayWidth <= 0f || texture.width <= displayWidth + 0.5f) {
                return texture;
            }
            var smooth = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, mipChain: true, linear) {
                filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, name = key,
            };
            DecodeInto(smooth, bytes, mask);
            UnityObjectUtil.Destroy(texture);
            return smooth;
        }

        /// <summary>
        /// Read a picture into <paramref name="texture"/>, keeping its mip chain and colour space. A JPG has no
        /// transparency, so <paramref name="mask"/>, a grey PNG of the same size, gives it: white is solid. False
        /// when either is not a PNG/JPG or their sizes differ.
        /// </summary>
        internal static bool DecodeInto(Texture2D texture, byte[] bytes, byte[] mask) {
            if (!texture.LoadImage(bytes)) {
                return false;
            }
            if (mask == null) {
                return true;
            }
            var alpha = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false);
            try {
                if (!alpha.LoadImage(mask) || alpha.width != texture.width || alpha.height != texture.height) {
                    return false;
                }
                Color32[] pixels = texture.GetPixels32(), masks = alpha.GetPixels32();
                for (int i = 0; i < pixels.Length; i++) {
                    pixels[i].a = masks[i].r;
                }
                // LoadImage makes a JPG's texture RGB24.
                texture.Reinitialize(texture.width, texture.height, TextureFormat.RGBA32, texture.mipmapCount > 1);
                texture.SetPixels32(pixels);
                texture.Apply();
                return true;
            } finally {
                UnityObjectUtil.Destroy(alpha);
            }
        }

        /// <summary>The transparency beside a JPG, <c>&lt;i&gt;.mask.png</c>, or null: a PNG has its own.</summary>
        internal static byte[] ReadMask(string path) {
            if (!string.Equals(Path.GetExtension(path), ".jpg", StringComparison.OrdinalIgnoreCase)) {
                return null;
            }
            string mask = Path.ChangeExtension(path, ".mask.png");
            return File.Exists(mask) ? File.ReadAllBytes(mask) : null;
        }

        /// <summary>
        /// The width an override image is drawn at in canonical pixels: the sidecar's Width (the
        /// original's size, as the extractor writes it), else its ScaleX as a fraction of the frame the
        /// image is drawn in (1600 for the screen, 1280 for a BOOK.BMX page); 0 without either, so it
        /// draws at its pixel size.
        /// </summary>
        internal static float SidecarDisplayWidth(string pngPath) =>
            ReadMetaData(pngPath) is not { } meta ? 0f
            : meta.Width > 0 ? meta.Width
            : meta.ScaleX > 0 ? (float)(meta.ScaleX * (IsBookImage(pngPath) ? 1280 : BakAgain.Graphics.Canonical.Width))
            : 0f;

        private static bool IsBookImage(string pngPath) =>
            string.Equals(Path.GetFileName(Path.GetDirectoryName(pngPath)), "BOOK", StringComparison.OrdinalIgnoreCase);

        /// <summary>The optional sidecar of an override PNG (<c>&lt;i&gt;.json</c> beside <c>&lt;i&gt;.png</c>), or null.</summary>
        internal static MetaData? ReadMetaData(string pngPath) {
            // Case-insensitive like the PNG lookup itself: "0.PNG" once read itself as JSON (TASK-1202).
            string name = Path.GetFileNameWithoutExtension(pngPath) + ".json";
            string dir = Path.GetDirectoryName(pngPath);
            string jsonPath = Directory.Exists(dir)
                ? Directory.EnumerateFiles(dir).FirstOrDefault(f =>
                    string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase))
                : null;
            return jsonPath != null ? JsonConvert.DeserializeObject<MetaData>(File.ReadAllText(jsonPath)) : null;
        }

        internal struct MetaData {
            public int Width { get; set; }
            public double ScaleX { get; set; }
            public double ScaleY { get; set; }
            // An HD billboard frame's per-instance variation (HdFrames), 0 = none: size as a fraction
            // (0.08 = up to +-8%), colour likewise.
            public double VarySize { get; set; }
            public double VaryColor { get; set; }
            public PictureLoop[] Loops { get; set; }
        }

        /// <param name="displayWidth">The width a sprite or a cutscene picture is drawn at (its sidecar), 0 for a
        /// texture: only those are drawn at a size other than their pixels.</param>
        /// <param name="linear">Read the pixels raw, not as sRGB.</param>
        private static Texture2D LoadTextureInternal(ProvideHandle provideHandle, float displayWidth = 0f, bool linear = false) {
            string path = provideHandle.ResourceManager.TransformInternalId(provideHandle.Location);
            byte[] bytes = File.ReadAllBytes(path);
            byte[] mask = ReadMask(path);
            string key = provideHandle.Location.PrimaryKey;
            if (!OverrideResourceLocator.IsBuiltInAddress(key)) {
                return DecodeOverride(key, bytes, displayWidth, linear, mask)
                    ?? throw new InvalidDataException($"Override image '{path}' is not a decodable PNG/JPG, or its mask is not a PNG of the same size.");
            }
            // A replacement for a built-in texture samples the way the built-in does.
            (TextureWrapMode wrap, bool builtInLinear) = BuiltInSamplingOf(key);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true, builtInLinear) {
                filterMode = FilterMode.Bilinear, wrapMode = wrap, anisoLevel = 1, name = key,
            };
            if (!DecodeInto(texture, bytes, mask)) {
                UnityObjectUtil.Destroy(texture);
                throw new InvalidDataException($"Override image '{path}' is not a decodable PNG/JPG, or its mask is not a PNG of the same size.");
            }

            return texture;
        }

        /// <summary>
        /// The import settings of the built-in texture at <paramref name="address"/>, beyond what they
        /// all share (bilinear, mipmapped, aniso 1): the clouds are data (density, thickness), so
        /// linear, and they tile; the moons are discs, so clamped. BuiltInAssetOverrideTests checks
        /// this against every built-in texture's importer.
        /// </summary>
        internal static (TextureWrapMode Wrap, bool Linear) BuiltInSamplingOf(string address) =>
            address.StartsWith("Enhanced/Sky/clouds_", StringComparison.Ordinal) ? (TextureWrapMode.Repeat, true)
            : address.StartsWith("Enhanced/Sky/moon_", StringComparison.Ordinal) ? (TextureWrapMode.Clamp, false)
            : (TextureWrapMode.Repeat, false);

        private static void LoadSprite(ProvideHandle provideHandle) {
            string path = provideHandle.ResourceManager.TransformInternalId(provideHandle.Location);
            float displayWidth = SidecarDisplayWidth(path);
            Texture2D texture = LoadTextureInternal(provideHandle, displayWidth);
            var sprite = texture != null
                ? Converters.SpriteUnityConverter.CreateSprite(texture, displayWidth)
                : null;

            CompleteOrFallBack(provideHandle, sprite, "Sprite");
        }

        private abstract class InternalOp {
            public static void Start(ProvideHandle provideHandle) {
                if (provideHandle.Location == null) {
                    return;
                }
                string path = provideHandle.ResourceManager.TransformInternalId(provideHandle.Location);
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) {
                    FallBack(provideHandle, new FileNotFoundException($"Override '{path}' not found."));
                    return;
                }

                if (provideHandle.Location != null && provideHandle.Location.ResourceType !=
                    typeof(UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle)) {
                    // Log only for actual resources, not for internal Addressables operations
                    // Check if the path is not null or empty before logging
                    if (!string.IsNullOrEmpty(path)) {
                        Logger.LogInformation("{ProviderName}: Loading override {ResourceType} '{Path}'",
                            nameof(OverrideResourceProvider), provideHandle.Location.ResourceType, path);
                    }
                }

                if (provideHandle.Location.ResourceType == typeof(Sprite)) {
                    LoadSprite(provideHandle);

                    return;
                }

                if (provideHandle.Location.ResourceType == typeof(IndexedTexture)) {
                    LoadIndexedTexture(provideHandle);

                    return;
                }

                if (provideHandle.Location.ResourceType == typeof(Texture2D)) {
                    LoadTexture(provideHandle);

                    return;
                }

                object result = LoadOverrideObject(
                    path, provideHandle.Location.ResourceType, provideHandle.Location.PrimaryKey);
                // A broken creature package has logged its one error; served as nothing, the creature draws as the original.
                if (result == null && provideHandle.Location.ResourceType == typeof(GameData.Resources.Animation.CreaturePackage)) {
                    provideHandle.Complete(result, true, null);
                    return;
                }
                CompleteOrFallBack(provideHandle, result, "Object");
            }
        }
    }

    internal class FrameCommandSerializationBinder : ISerializationBinder {
        public Type BindToType(string assemblyName, string typeName) {
            var type = Type.GetType($"GameData.Resources.Animation.FrameCommands.{typeName}, {typeof(FrameCommand).Assembly.FullName}");
            if (type != null && typeof(FrameCommand).IsAssignableFrom(type)) {
                return type;
            }

            throw new NotImplementedException($"Type binding not implemented for {typeName}");
        }

        public void BindToName(Type serializedType, out string assemblyName, out string typeName) {
            if (typeof(FrameCommand).IsAssignableFrom(serializedType)) {
                assemblyName = serializedType.Assembly.FullName;
                typeName = serializedType.FullName;
            } else {
                throw new NotImplementedException($"Type binding not implemented for {serializedType}");
            }
        }
    }
}