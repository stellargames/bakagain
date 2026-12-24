namespace BakAgain.UI.InputCore {
    using System.Collections.Generic;
    using System.Linq;
    using UnityEngine;
    using UnityEngine.InputSystem;

    /// <summary>One remappable binding: an action's binding at <see cref="Index"/> (a composite's part
    /// for the walking keys).</summary>
    public sealed class RebindSlot {
        public RebindSlot(string id, string group, string labelKey, InputAction action, int index,
            string letter = null, bool second = false, string section = null, bool mouseButton = false) {
            Id = id;
            Group = group;
            LabelKey = labelKey;
            Action = action;
            Index = index;
            Letter = letter;
            Second = second;
            Section = section;
            MouseButton = mouseButton;
            DefaultPath = action.bindings[index].path;
        }

        /// <summary>The slot's PlayerPrefs name, after <see cref="InputBindings.PrefsPrefix"/>.</summary>
        public string Id { get; }

        /// <summary>The keys that are live together (<see cref="InputBindings.Walk"/>, <see cref="InputBindings.Combat"/>,
        /// <see cref="InputBindings.Menus"/>): a key swaps only with a slot in its own group.</summary>
        public string Group { get; }

        /// <summary>The UiTemplates key of the slot's caption.</summary>
        public string LabelKey { get; }

        /// <summary>A hotkey's letter or digit, for its caption; null otherwise.</summary>
        public string Letter { get; }

        /// <summary>The action's second key (the arrows beside WASD, keypad Enter beside Enter).</summary>
        public bool Second { get; }

        /// <summary>The page heading it is listed under when not its group's own (the hotkeys, the modifiers).</summary>
        public string Section { get; }

        /// <summary>Click or inspect: only a mouse button can take it (UI Toolkit needs a pointer's button).</summary>
        public bool MouseButton { get; }

        public InputAction Action { get; }
        public int Index { get; }
        public string DefaultPath { get; }

        /// <summary>A gamepad row: it takes only a pad control.</summary>
        public bool IsPadRow => DefaultPath.StartsWith("<Gamepad>", System.StringComparison.Ordinal);
        public string Path => Action.bindings[Index].effectivePath;
    }

    /// <summary>
    /// The player's remapped keys (TASK-1080): saved per slot in PlayerPrefs, like the other options,
    /// and applied over the defaults when the input source starts. A key another slot holds swaps
    /// with it, so no two slots ever share one.
    /// </summary>
    public static class InputBindings {
        public const string PrefsPrefix = "input binding ";

        /// <summary>The slot groups: travel, the fight, and every menu and hotkey.</summary>
        public const string Walk = "walk", Combat = "combat", Menus = "menus";

        /// <summary>The pad's groups: a button can mean one thing in a menu and another in travel; options and
        /// the pointer switch (<see cref="PadBoth"/>) are live in both.</summary>
        public const string PadMenus = "pad menus", PadTravel = "pad travel", PadBoth = "pad both";

        /// <summary>The path of a slot bound to nothing (a cleared gamepad row, forum p213).</summary>
        public const string Unbound = "";

        /// <summary>The slot's saved binding (<see cref="Unbound"/> when cleared), or null while it keeps its default.</summary>
        public static string Saved(string id) =>
            PlayerPrefs.HasKey(PrefsPrefix + id) ? PlayerPrefs.GetString(PrefsPrefix + id) : null;

        /// <summary>Raised after a load, a change or a reset, for what mirrors a binding elsewhere
        /// (<see cref="UiPointerBindings"/>).</summary>
        public static event System.Action Changed;

        /// <summary>Applies every saved binding. A slot with nothing saved keeps its default.</summary>
        public static void Load(IEnumerable<RebindSlot> slots) {
            foreach (RebindSlot slot in slots) {
                string saved = Saved(slot.Id);
                if (saved != null) {
                    slot.Action.ApplyBindingOverride(slot.Index, saved);
                }
            }
            Changed?.Invoke();
        }

        /// <summary>Binds <paramref name="slot"/> to <paramref name="path"/> and saves it; a slot that
        /// held the path takes this slot's old one.</summary>
        public static void Set(IReadOnlyList<RebindSlot> slots, RebindSlot slot, string path) {
            string old = slot.Path;
            foreach (RebindSlot other in slots) {
                if (other == slot || !LiveTogether(other, slot) || !SystemInputSource.SameControl(other.Path, path)) {
                    continue;
                }
                // A slot of both pad screens can be handed a button the other screen uses: that one takes the
                // button it gave up.
                foreach (RebindSlot third in slots) {
                    if (third != slot && third != other && LiveTogether(third, other) && SystemInputSource.SameControl(third.Path, old)) {
                        Apply(third, path);
                    }
                }
                Apply(other, old);
            }
            Apply(slot, path);
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        /// <summary>Whether the slot's action has a gamepad button row of its own, so this keyboard row takes no pad button.</summary>
        public static bool HasPadRow(IReadOnlyList<RebindSlot> slots, RebindSlot slot) =>
            !slot.IsPadRow && slots.Any(s => s.Action == slot.Action && s.Group == PadMenus);

        /// <summary>Back to the defaults; the saved bindings are forgotten.</summary>
        public static void Reset(IEnumerable<RebindSlot> slots) {
            foreach (RebindSlot slot in slots) {
                slot.Action.RemoveBindingOverride(slot.Index);
                PlayerPrefs.DeleteKey(PrefsPrefix + slot.Id);
            }
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        /// <summary>Every slot's binding now, by slot id: what <see cref="Restore"/> puts back (the Enhanced
        /// settings screen's Cancel).</summary>
        public static IReadOnlyDictionary<string, string> Snapshot(IEnumerable<RebindSlot> slots) =>
            slots.ToDictionary(s => s.Id, s => s.Path);

        /// <summary>Puts every slot in <paramref name="snapshot"/> back on its binding, prefs included.</summary>
        public static void Restore(IReadOnlyList<RebindSlot> slots, IReadOnlyDictionary<string, string> snapshot) {
            foreach (RebindSlot slot in slots) {
                if (snapshot.TryGetValue(slot.Id, out string path)) {
                    Apply(slot, path);
                }
            }
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        /// <summary>Whether any slot is bound otherwise than in <paramref name="snapshot"/>.</summary>
        public static bool Differs(IEnumerable<RebindSlot> slots, IReadOnlyDictionary<string, string> snapshot) =>
            slots.Any(s => snapshot.TryGetValue(s.Id, out string path) && path != s.Path);

        private static void Apply(RebindSlot slot, string path) {
            if (path == slot.DefaultPath) {
                slot.Action.RemoveBindingOverride(slot.Index);
                PlayerPrefs.DeleteKey(PrefsPrefix + slot.Id);
            } else {
                slot.Action.ApplyBindingOverride(slot.Index, path);
                PlayerPrefs.SetString(PrefsPrefix + slot.Id, path);
            }
        }

        // Live at the same time: the same group, or a pad button of both screens against either.
        private static bool LiveTogether(RebindSlot a, RebindSlot b) =>
            a.Group == b.Group || (a.Group == PadBoth && IsPad(b)) || (b.Group == PadBoth && IsPad(a));

        private static bool IsPad(RebindSlot slot) => slot.Group is PadMenus or PadTravel;
    }
}
