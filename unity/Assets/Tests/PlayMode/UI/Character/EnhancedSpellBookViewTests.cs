namespace BakAgain.Tests.PlayMode.UI.Character {
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using BakAgain.CutScenes;
    using BakAgain.UI.Character;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Spells;
    using NUnit.Framework;
    using UnityEngine.UIElements;

    /// <summary>The Enhanced spellbook on the character sheet (TASK-1294).</summary>
    [TestFixture]
    public class EnhancedSpellBookViewTests {
        private VisualElement _host;
        private EnhancedSpellBookView _book;
        private int _exits;

        [SetUp]
        public void SetUp() {
            _host = new VisualElement();
            _book = new EnhancedSpellBookView();
            _exits = 0;
            var page = new SpellBookPage("INVSPELL.DAT");
            page.Groups.Add(Group(1));
            page.Groups.Add(Group(2, 3, 4));
            page.Groups.Add(Group(20));
            // Spells 3, 4 and 20 are known: nothing in the first school.
            _book.RenderAsync(_host, page, new ushort[] { 1 << 3 | 1 << 4, 1 << 4, 0 }, "Exit", () => _exits++,
                new Documentation()).Forget();
        }

        [Test]
        public void ItOpensAtTheFirstSchoolWithAKnownSpellAndDescribesIt() {
            CollectionAssert.AreEqual(new[] { "spellbook_school_1", "spellbook_school_2", "spellbook_spell_3", "spellbook_spell_4", "spellbook_exit" },
                _book.Buttons.Select(b => b.name).ToArray());
            Assert.IsFalse(_host.Q("spellbook_school_0").enabledSelf, "a school with no known spell cannot be opened");
            CollectionAssert.AreEqual(new[] { "Spell 3", "Effect 3", "Cost 3" }, About(), "an empty line leaves no gap");
        }

        [Test]
        public void PressingASpellASchoolAndTheExitDoTheirWork() {
            var changes = 0;
            _book.Changed += () => changes++;

            EnhancedSpellBookView.Press(_host.Q<Button>("spellbook_spell_4"));
            Assert.AreEqual("Spell 4", About()[0]);
            Assert.AreEqual(0, changes);

            EnhancedSpellBookView.Press(_host.Q<Button>("spellbook_school_2"));
            Assert.AreEqual("Spell 20", About()[0]);
            Assert.AreEqual(1, changes, "the keyboard's buttons follow the page");

            EnhancedSpellBookView.Press(_host.Q<Button>("spellbook_exit"));
            Assert.AreEqual(1, _exits);

            _book.Clear();
            Assert.AreEqual(0, _host.childCount);
            Assert.IsEmpty(_book.Buttons);
        }

        [Test]
        public void ALoadOvertakenByAReopenShowsNothingAndSaysSo() {
            var held = new Held();
            var page = new SpellBookPage("INVSPELL.DAT");
            page.Groups.Add(Group(3));
            var host = new VisualElement();
            var book = new EnhancedSpellBookView();
            UniTask<bool> first = book.RenderAsync(host, page, new ushort[] { 1 << 3 }, "Exit", () => { }, held);

            book.Clear();   // the sheet was left (or the book reopened) before the load finished
            held.Release();

            Assert.AreEqual(UniTaskStatus.Succeeded, first.Status);
            Assert.IsFalse(first.GetAwaiter().GetResult(), "the caller must not push an input layer for it");
            Assert.AreEqual(0, host.childCount);
        }

        private sealed class Held : IResourceCache {
            private readonly UniTaskCompletionSource _gate = new();

            public void Release() => _gate.TrySetResult();

            public async UniTask<T> GetOrLoadAsync<T>(string key) where T : class {
                await _gate.Task;
                return null;
            }

            public void Clear() { }
        }

        private string[] About() => _host.Q("enhanced-spells__about").Query<Label>().ToList().Select(l => l.text).ToArray();

        private static SpellBookGroup Group(params int[] spells) => new() {
            Spells = spells.Select(id => new SpellBookEntry { SpellId = id, Name = $"Spell {id}" }).ToList(),
        };

        private sealed class Documentation : IResourceCache {
            public UniTask<T> GetOrLoadAsync<T>(string key) where T : class =>
                UniTask.FromResult(key == "SPELLDOC.DAT" ? Spells() as T : null);

            public void Clear() { }

            private static SpellDescriptions Spells() {
                var spells = (SpellDescriptions)Activator.CreateInstance(typeof(SpellDescriptions), "SPELLDOC.DAT");
                spells.Spells = new[] { 3, 4, 20 }.Select(id => new SpellDescription {
                    SpellNumber = id, Name = $"Spell {id}", Cost = $"Cost {id}", Effect = $"Effect {id}", EffectLine2 = "",
                }).ToList();
                return spells;
            }
        }
    }
}
