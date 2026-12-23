namespace BakAgain.Tests.Editor.UI {
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Spells;
    using NUnit.Framework;
    using UnityEngine.UIElements;

    /// <summary>The Classic spell book's rune boxes (charScreen_drawSpellBookForActor @0x57bf0).</summary>
    public class SpellBookPageBoxTests {
        [Test]
        public void ARuneBoxsOutlineIsOneOriginalPixelThick() {
            var host = new VisualElement();
            var page = new SpellBookPage("INVSPELL.DAT");
            page.Groups.Add(new SpellBookGroup());

            new BakAgain.UI.Character.SpellBookPageView().RenderAsync(host, page, new ushort[3], null, null).Forget();

            IStyle box = host.Q("BakSpellBookBox").style;
            Assert.AreEqual(5f, box.borderLeftWidth.value);
            Assert.AreEqual(5f, box.borderRightWidth.value);
            Assert.AreEqual(6f, box.borderTopWidth.value);
            Assert.AreEqual(6f, box.borderBottomWidth.value);
        }
    }
}
