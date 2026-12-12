namespace BakAgain.Tests.Editor.UI.InGame {
    using BakAgain.UI.InGame;
    using GameData;
    using NUnit.Framework;
    using UnityEngine;

    /// <summary>TASK-1279: the portraits' condition icons are cut from the game's own pictures.</summary>
    public class ConditionIconsTests {
        // w x h art, colour by u, v from the upper left.
        private static Texture2D Art(int w, int h, System.Func<float, float, Color> at) {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) t.SetPixel(x, y, at((x + 0.5f) / w, 1f - (y + 0.5f) / h));
            t.Apply();
            return t;
        }

        private static Color At(ActorCondition condition, Texture2D art, float u, float v) {
            Texture2D stone = Art(165, 168, (_, _) => new Color(0.4f, 0.4f, 0.2f));
            Texture2D icon = ConditionIcons.Draw(condition, stone, art);
            Color c = icon.GetPixelBilinear(u, 1f - v);
            Object.DestroyImmediate(stone);
            Object.DestroyImmediate(icon);
            if (art != null) Object.DestroyImmediate(art);
            return c;
        }

        [Test]
        public void TheSkullOnTheKeyIsTurnedUpright() {
            // Its crown is at the left end of the key (green here), its jaw towards the shaft (blue).
            Texture2D Key() => Art(200, 90, (u, _) => u < 0.225f ? Color.green : u < 0.45f ? Color.blue : Color.white);
            Color crown = At(ActorCondition.NearDeath, Key(), 0.5f, 0.35f), jaw = At(ActorCondition.NearDeath, Key(), 0.5f, 0.65f);
            Assert.Greater(crown.g, 0.9f, "the crown is up");
            Assert.Greater(jaw.b, 0.9f, "the jaw is down");
        }

        [Test]
        public void OnlyTheHeartIsTakenFromItsButton([Values(ActorCondition.Sick, ActorCondition.Healing)] ActorCondition condition) {
            Texture2D button = Art(165, 168, (u, v) => Mathf.Abs(u - 0.5f) + Mathf.Abs(v - 0.5f) < 0.25f ? new Color(0.5f, 0.07f, 0f) : new Color(0.1f, 0.1f, 0.9f));
            Color heart = At(condition, button, 0.5f, 0.5f);
            Assert.Less(heart.b, heart.r, "the heart, not the stone round it");
            Assert.AreEqual(condition == ActorCondition.Sick, heart.g > 0.6f * heart.r, "sallow when sick, red when healing");
        }

        [Test]
        public void ArtWithNothingToShowLeavesABareStone() {
            Color c = At(ActorCondition.Drunk, Art(20, 20, (_, _) => Color.clear), 0.5f, 0.5f);
            Assert.AreEqual(1f, c.a, 0.01f);
        }

        [Test]
        public void TheBlackCrossNeedsNoArt() {
            Assert.Less(At(ActorCondition.Plagued, null, 0.5f, 0.6f).maxColorComponent, 0.3f);
        }
    }
}
