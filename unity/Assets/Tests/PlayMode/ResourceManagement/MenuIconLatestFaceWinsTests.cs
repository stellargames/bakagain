namespace BakAgain.Tests.PlayMode.ResourceManagement {
    using System.Collections;
    using BakAgain.Core;
    using BakAgain.ResourceManagement.Loaders;
    using Microsoft.Extensions.Logging.Abstractions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;

    /// <summary>
    /// A button wears the face it was asked for LAST, whichever sprite arrives first (TASK-947).
    /// </summary>
    /// <remarks>
    /// A rebuild asks for the lit faces; a screen that gates the entry straight after asks for the bare
    /// stone. When the stone was already loaded it went on at once and the lit face, arriving later,
    /// painted over it: the combat menu's bare stones during an item summon's tile pick kept their icons.
    /// </remarks>
    public class MenuIconLatestFaceWinsTests {
        private const int Lit = 28;                                   // COMBAT's Defend face
        private const int Bare = UserInterfaceLoader.DisabledButtonIcon;

        [UnityTest]
        public IEnumerator ALitFaceArrivingLateDoesNotPaintOverTheBareStoneAskedForAfterIt() {
            ResourceManagementInitializer.InitializeResourceManagement();
            var host = new GameObject("~MenuIconHost");
            var settings = BakAgain.Tests.TestSupport.TestPanelSettings.Create();
            try {
                var document = host.AddComponent<UIDocument>();
                document.panelSettings = settings;
                var warm = new VisualElement();
                var button = new VisualElement();
                document.rootVisualElement.Add(warm);
                document.rootVisualElement.Add(button);
                var icons = new MenuIconLoader(null, NullLogger.Instance);

                icons.LoadAndApplyIcon(warm, Bare);   // the stone is loaded already, as it was live
                for (int frame = 0; frame < 30 && warm.style.backgroundImage.value.sprite == null; frame++) {
                    yield return null;
                }
                Sprite stone = warm.style.backgroundImage.value.sprite;
                Assert.IsNotNull(stone, "the control: the stone loads");

                icons.LoadAndApplyIcon(button, Lit);   // not loaded yet: arrives on a later update
                icons.LoadAndApplyIcon(button, Bare);  // cached: on at once
                for (int frame = 0; frame < 30; frame++) {
                    yield return null;
                }

                Assert.AreSame(stone, button.style.backgroundImage.value.sprite, "the bare stone stays");
                icons.ReleaseHandles();
            } finally {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(settings);
            }
        }
    
        /// <summary>
        /// A cached sprite that was destroyed is loaded again, not applied. A mod's override sprite is
        /// destroyed when its handle is released (OverrideResourceProvider.Release), and a load still in
        /// flight at a ReleaseHandles cached one: the HUD threw MissingReferenceException on its next
        /// rebuild (enhanced-icons mod).
        /// </summary>
        [UnityTest]
        public IEnumerator ADestroyedCachedSpriteIsLoadedAgainNotApplied() {
            ResourceManagementInitializer.InitializeResourceManagement();
            var host = new GameObject("~MenuIconHost");
            var settings = BakAgain.Tests.TestSupport.TestPanelSettings.Create();
            var texture = new Texture2D(4, 4);
            try {
                var document = host.AddComponent<UIDocument>();
                document.panelSettings = settings;
                var button = new VisualElement();
                document.rootVisualElement.Add(button);
                var icons = new MenuIconLoader(null, NullLogger.Instance);
                string key = (string)typeof(MenuIconLoader).GetMethod("IconKeyForCombined",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    .Invoke(null, new object[] { Bare });
                var cache = (System.Collections.Generic.Dictionary<string, Sprite>)typeof(MenuIconLoader)
                    .GetField("_spriteCache", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .GetValue(icons);
                Sprite stale = Sprite.Create(texture, new Rect(0, 0, 4, 4), Vector2.zero);
                cache[key] = stale;
                Object.DestroyImmediate(stale);

                Assert.DoesNotThrow(() => icons.LoadAndApplyIcon(button, Bare));
                for (int frame = 0; frame < 30 && button.style.backgroundImage.value.sprite == null; frame++) {
                    yield return null;
                }

                Assert.IsTrue(button.style.backgroundImage.value.sprite != null, "the stone was loaded again");
                icons.ReleaseHandles();
            } finally {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(settings);
                Object.DestroyImmediate(texture);
            }
        }
}
}
