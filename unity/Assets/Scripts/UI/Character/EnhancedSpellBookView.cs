namespace BakAgain.UI.Character {
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using BakAgain.CutScenes;
    using BakAgain.Graphics;
    using BakAgain.ResourceManagement.Converters;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Font;
    using GameData.Resources.Spells;
    using UnityEngine;
    using UnityEngine.UIElements;
    using PageRules = GameData.Resources.Spells.SpellBookPageView;

    /// <summary>
    /// The character sheet's spellbook as a book to read in (Enhanced; owner, 2026-12-14): one school at a
    /// time, its known spells one a line with their symbols, and the pointed-at spell's cost and description
    /// on the right. The faithful page is <see cref="SpellBookPageView"/>.
    /// </summary>
    /// <remarks>Places and colours are the theme's (<c>.enhanced-spells*</c>).</remarks>
    internal sealed class EnhancedSpellBookView {
        internal const string RootClass = "enhanced-spells";
        internal const string LineClass = "enhanced-spells__line";
        internal const string SchoolClass = "enhanced-spells__school";
        private const string OpenSuffix = "--open";

        private readonly List<Button> _schools = new();
        private readonly Dictionary<int, Sprite> _runes = new();
        private readonly List<Sprite> _made = new();   // symbols drawn from SPELL.FNT here, ours to destroy
        private SpellBookPage _page;
        private ushort[] _known;
        private SpellDescriptions _descriptions;
        private VisualElement _root, _list, _about;
        private Button _exit;
        private int _generation;

        /// <summary>The buttons changed: the keyboard's list of them must follow.</summary>
        internal event Action Changed;

        /// <summary>What can be pressed now, in reading order: the schools, the open school's spells, the way out.</summary>
        internal IEnumerable<Button> Buttons => _root == null ? Enumerable.Empty<Button>()
            : _schools.Where(b => b.enabledSelf).Concat(_list.Query<Button>().ToList()).Append(_exit);

        internal void Clear() {
            _generation++;
            _root?.RemoveFromHierarchy();
            _root = null;
            _schools.Clear();
            _runes.Clear();
            foreach (Sprite made in _made) {
                if (made == null) continue;
                UnityEngine.Object.Destroy(made.texture);
                UnityEngine.Object.Destroy(made);
            }
            _made.Clear();
        }

        /// <returns>False when the book was closed or reopened while it loaded: nothing was shown.</returns>
        internal async UniTask<bool> RenderAsync(VisualElement host, SpellBookPage page, ushort[] known,
            string exitCaption, Action exit, IResourceCache resources) {
            Clear();
            int generation = _generation;
            _page = page;
            _known = known;
            _descriptions = await resources.GetOrLoadAsync<SpellDescriptions>("SPELLDOC.DAT");
            Dictionary<int, Sprite> runes = await RunesAsync(resources);
            var icons = new List<Sprite>();
            foreach (SpellBookGroup group in page.Groups) {
                icons.Add(await resources.GetOrLoadAsync<Sprite>($"{SpellBookPageLayout.IconSet}#{group.Icon}"));
            }
            if (generation != _generation) return false;   // closed while loading
            foreach ((int id, Sprite rune) in runes) _runes[id] = rune;

            _root = Element(RootClass);
            VisualElement schools = Element("enhanced-spells__schools");
            _root.Add(schools);
            for (var i = 0; i < page.Groups.Count; i++) {
                int school = i;
                Button button = Pressable($"spellbook_school_{school}", () => Open(school));
                button.AddToClassList(SchoolClass);
                if (icons[i] != null) button.style.backgroundImage = new StyleBackground(icons[i]);
                button.SetEnabled(PageRules.KnownIn(page.Groups[i], known).Count > 0);
                _schools.Add(button);
                schools.Add(button);
            }
            _root.Add(_list = Element("enhanced-spells__list"));
            _root.Add(_about = Element("enhanced-spells__about"));
            _exit = Pressable("spellbook_exit", exit);
            _exit.AddToClassList("enhanced-plate");
            _exit.AddToClassList("enhanced-spells__exit");
            GameFontText.Caption(_exit, exitCaption);
            _root.Add(_exit);
            host.Add(_root);
            Open(Mathf.Max(0, _schools.FindIndex(b => b.enabledSelf)));
            return true;
        }

        /// <summary>Turns to a school's page, with its first spell described.</summary>
        internal void Open(int school) {
            for (var i = 0; i < _schools.Count; i++) {
                _schools[i].EnableInClassList(SchoolClass + OpenSuffix, i == school);
            }
            _list.Clear();
            _about.Clear();
            foreach (SpellBookEntry entry in PageRules.KnownIn(_page.Groups[school], _known)) {
                Button line = null;
                line = Pressable($"spellbook_spell_{entry.SpellId}", () => Describe(entry, line));
                line.AddToClassList(LineClass);
                VisualElement rune = Element("enhanced-spells__rune");
                if (_runes.TryGetValue(entry.SpellId, out Sprite sprite)) {
                    rune.style.backgroundImage = new StyleBackground(sprite);
                }
                line.Add(rune);
                line.Add(Text(entry.Name, "enhanced-spells__name"));
                // Pointing, a tap and the keyboard's focus all read the spell.
                line.RegisterCallback<PointerEnterEvent>(_ => Describe(entry, line));
                line.RegisterCallback<FocusInEvent>(_ => Describe(entry, line));
                _list.Add(line);
                if (_list.childCount == 1) Describe(entry, line);
            }
            Changed?.Invoke();
        }

        private void Describe(SpellBookEntry entry, VisualElement line) {
            foreach (VisualElement other in _list.Children()) {
                other.EnableInClassList(LineClass + OpenSuffix, other == line);
            }
            _about.Clear();
            SpellDescription spell = _descriptions?.Spells?.Find(s => s.SpellNumber == entry.SpellId);
            _about.Add(Text(entry.Name, "enhanced-spells__title"));
            if (spell == null) return;
            foreach (string text in new[] { spell.Effect, spell.EffectLine2, spell.Cost, spell.Damage, spell.Duration, spell.LineOfSight }) {
                if (SpellInfoPanel.LineAdvances(text)) _about.Add(Text(text, "enhanced-spells__fact"));
            }
        }

        /// <summary>Each spell's symbol, as the casting ring draws it: the six SYMBOL files name the glyphs.</summary>
        private async UniTask<Dictionary<int, Sprite>> RunesAsync(IResourceCache resources) {
            const string fontKey = "SPELL.FNT";
            var font = await resources.GetOrLoadAsync<FontResource>(fontKey);
            var palette = await resources.GetOrLoadAsync<GameData.Resources.Palette.PaletteResource>(
                GameData.PaletteMapping.GetPaletteFor(CastRingLayout.IconSet));
            var runes = new Dictionary<int, Sprite>();
            for (var file = 1; file <= SpellBookPageLayout.Rows; file++) {
                var school = await resources.GetOrLoadAsync<SpellSymbolLayout>($"SYMBOL{file}.DAT");
                if (school?.Nodes == null) continue;
                foreach (SpellSymbolNode node in school.Nodes) {
                    string key = FontGlyphConverter.ModPictureKey(fontKey, node.FontGlyph);
                    Sprite picture = key == null ? null : await resources.GetOrLoadAsync<Sprite>(key);
                    if (picture == null && font != null) {
                        picture = FontGlyphConverter.ToSprite(font, font.GlyphFor(node.FontGlyph), Color.white, palette);
                        if (picture != null) _made.Add(picture);
                    }
                    if (picture != null) runes[node.SpellId] = picture;
                }
            }
            return runes;
        }

        /// <summary>What pressing a button does, for the keyboard.</summary>
        internal static void Press(Button button) => (button.userData as Action)?.Invoke();

        private static Button Pressable(string name, Action press) => new(press) { name = name, userData = press };

        private static VisualElement Element(string cssClass) {
            var element = new VisualElement { name = cssClass, pickingMode = PickingMode.Ignore };
            element.AddToClassList(cssClass);
            return element;
        }

        private static Label Text(string text, string cssClass) {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.AddToClassList(cssClass);
            label.style.whiteSpace = WhiteSpace.Normal;
            GameFontText.Apply(label);
            return label;
        }
    }
}
