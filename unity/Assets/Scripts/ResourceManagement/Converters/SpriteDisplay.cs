namespace BakAgain {
    using UnityEngine;

    /// <summary>
    /// The size a sprite is DRAWN at in canonical pixels. The game's own art draws at its pixel size; a mod's
    /// sharper image draws at the size its sidecar gives (see <see cref="SpriteUnityConverter.CreateSprite"/>),
    /// so a 2x icon takes the place of the original instead of doubling it.
    /// </summary>
    public static class SpriteDisplay {
        /// <summary>The pixels-per-unit every sprite drawn at its pixel size is made with.</summary>
        public const float PixelsPerUnit = 100f;

        public static Vector2 DisplaySize(this Sprite sprite) =>
            sprite.rect.size * (PixelsPerUnit / sprite.pixelsPerUnit);

        public static float DisplayWidth(this Sprite sprite) => sprite.DisplaySize().x;

        public static float DisplayHeight(this Sprite sprite) => sprite.DisplaySize().y;
    }
}
