namespace BakAgain.ResourceManagement.Converters {
    using GameData.Resources;
    using GameData.Resources.Image;
    using UnityEngine;

    internal class SpriteUnityConverter : UnityConverterBase<Sprite> {

        public override Sprite Convert(IResource resource, string subResourceId) {

            var image = resource as ImageResource;
            // Strip sub-resource suffixes ([N] or #N) to get the base filename for palette lookup
            string baseId = resource.Id.Split('[', '#')[0];
            // Forward the sub-image index so PaletteMapping can override the palette for a specific
            // BMX frame (e.g. the Contents Exit icon BICONS1/2 #66 -> CONTENTS.PAL). -1 = whole image.
            int subImage = ParseSubImageIndex(resource.Id);
            // The requested key — not resource.Id, which is the extractor's "NAME.BMX[0]" and never
            // carries the suffix — is where a host palette is named.
            string host = GameData.PaletteMapping.HostPaletteOf(subResourceId ?? string.Empty);
            Color[] colors = host == null
                ? LoadPalette(baseId, subImage)
                : LoadPaletteOver(baseId, subImage, host);
            // BMX sub-images use palette index 0 as transparent; SCX backgrounds do not
            bool isSubImage = image is BmImage;
            Texture2D texture = ConvertToTexture(image, colors, transparentIndex0: isSubImage);

            return CreateSprite(texture);
        }

        // FullRect, not Sprite.Create's default Tight: UI Toolkit draws a sprite through its mesh, and a
        // tight mesh traced around pixel art leaves thin strokes outside it. The town's "Exit" cursor
        // lost the lower right of its "t" that way (TASK-908). FontGlyphConverter does the same.
        /// <summary>A sprite of the whole texture.</summary>
        /// <param name="displayWidth">The width it is DRAWN at in canonical pixels, when that is not its
        /// pixel width (a mod's sharper image, sized by its sidecar); 0 for the pixel width. Carried in
        /// pixelsPerUnit, which UI code reads back through <see cref="BakAgain.SpriteDisplay.DisplaySize"/>.</param>
        internal static Sprite CreateSprite(Texture2D texture, float displayWidth = 0f) =>
            Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f),
                pixelsPerUnit: displayWidth > 0f ? SpriteDisplay.PixelsPerUnit * texture.width / displayWidth
                    : SpriteDisplay.PixelsPerUnit,
                extrude: 0, meshType: SpriteMeshType.FullRect);

        // Extract the sub-image index from a resource id like "BICONS1.BMX#66" or "BICONS1.BMX[66]".
        // Returns -1 when there is no sub-resource suffix (the whole image).
        private static int ParseSubImageIndex(string id) {
            int sep = id.IndexOfAny(new[] { '#', '[' });
            if (sep < 0) {
                return -1;
            }
            string rest = id.Substring(sep + 1).TrimEnd(']');
            return int.TryParse(rest, out int n) ? n : -1;
        }
    }
}