namespace BakAgain.UI.InGame.MapNotes {
    using System;
    using System.Threading;
    using BakAgain.UI.InputCore;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.GameState;
    using GameData.Resources.Layout;
    using UnityEngine;
    using UnityEngine.UIElements;

    public enum MapNoteEdit { Cancelled, Saved, Deleted }

    /// <summary>
    /// The map-note editor over the overhead map (TASK-873): the six icons, the text, Save, Delete, Cancel.
    /// Typing goes through the input stack as on the save screen (a <see cref="ScreenInputLayer"/> that
    /// wants text); a touch device opens its own keyboard. Up/Down or Tab change the icon, Enter saves,
    /// Esc cancels.
    /// </summary>
    public sealed class MapNoteEditor : IScreenInput {
        private static readonly MapNoteIcon[] Icons = (MapNoteIcon[])Enum.GetValues(typeof(MapNoteIcon));

        private readonly UniTaskCompletionSource<MapNoteEdit> _done = new();
        private readonly VisualElement[] _iconButtons = new VisualElement[Icons.Length];
        private Label _text;
        private MapNoteIcon _icon;
        private string _value;
        private TouchScreenKeyboard _osk;

        /// <summary>Opens the editor on <paramref name="note"/>; on Save its icon and text are written back.</summary>
        public static async UniTask<MapNoteEdit> ShowAsync(VisualElement viewport, InputLayerStack stack, MapNote note,
            bool existing, EnhancedMapLayout layout, CancellationToken abandoned) {
            var editor = new MapNoteEditor { _icon = note.Icon, _value = note.Text };
            VisualElement scrim = editor.Build(viewport, existing, layout);
            var layer = new ScreenInputLayer("map-note-editor", editor);
            stack?.Push(layer);
            if (TouchScreenKeyboard.isSupported) {
                editor._osk = TouchScreenKeyboard.Open(editor._value, TouchScreenKeyboardType.Default,
                    autocorrection: true, multiline: false);
            }
            try {
                using (abandoned.Register(() => editor._done.TrySetResult(MapNoteEdit.Cancelled))) {
                    UniTask<MapNoteEdit> result = editor._done.Task;
                    while (!result.Status.IsCompleted()) {
                        editor.PollKeyboard();
                        await UniTask.Yield();
                    }
                    MapNoteEdit outcome = await result;
                    if (outcome == MapNoteEdit.Saved) {
                        note.Icon = editor._icon;
                        note.Text = editor._value;
                    }
                    return outcome;
                }
            } finally {
                if (editor._osk != null) {
                    editor._osk.active = false;
                }
                stack?.Remove(layer);
                scrim.RemoveFromHierarchy();
            }
        }

        private VisualElement Build(VisualElement viewport, bool existing, EnhancedMapLayout layout) {
            float h = Mathf.Max(1f, viewport.contentRect.height);
            float font = layout.NoteFontFraction * h;
            var scrim = new VisualElement {
                name = "BakMapNoteEditor",
                pickingMode = PickingMode.Position,
                style = {
                    position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0,
                    alignItems = Align.Center, justifyContent = Justify.Center, backgroundColor = new Color(0, 0, 0, 0.35f),
                },
            };
            var panel = new VisualElement {
                style = {
                    width = Length.Percent(layout.NoteEditorWidthFraction * 100f),
                    height = Length.Percent(layout.NoteEditorHeightFraction * 100f),
                    backgroundImage = EnhancedArt.Load("marble"),
                    paddingLeft = font, paddingRight = font, paddingTop = font * 0.6f, paddingBottom = font * 0.6f,
                    justifyContent = Justify.SpaceBetween,
                },
            };
            scrim.Add(panel);

            var icons = new VisualElement { style = { flexDirection = FlexDirection.Row, justifyContent = Justify.SpaceAround } };
            for (int i = 0; i < Icons.Length; i++) {
                MapNoteIcon icon = Icons[i];
                var b = new VisualElement {
                    name = "BakMapNoteIcon" + icon,
                    pickingMode = PickingMode.Position,
                    style = {
                        width = font * 2.4f, height = font * 2.4f,
                        backgroundImage = new StyleBackground(MapNoteIcons.Texture(icon)),
                        borderTopWidth = 3, borderBottomWidth = 3, borderLeftWidth = 3, borderRightWidth = 3,
                        borderTopLeftRadius = font * 1.2f, borderTopRightRadius = font * 1.2f,
                        borderBottomLeftRadius = font * 1.2f, borderBottomRightRadius = font * 1.2f,
                    },
                };
                b.RegisterCallback<PointerDownEvent>(_ => SetIcon(icon));
                _iconButtons[i] = b;
                icons.Add(b);
            }
            panel.Add(icons);

            _text = new Label {
                name = "BakMapNoteTextBox",
                pickingMode = PickingMode.Position,
                style = {
                    fontSize = font, backgroundImage = EnhancedArt.Load("parchment"), color = new Color(0.16f, 0.12f, 0.08f),
                    paddingLeft = font * 0.4f, paddingRight = font * 0.4f, minHeight = font * 1.8f,
                    unityTextAlign = TextAnchor.MiddleLeft, whiteSpace = WhiteSpace.Normal,
                },
            };
            _text.RegisterCallback<PointerDownEvent>(_ => {
                if (TouchScreenKeyboard.isSupported && (_osk == null || _osk.status != TouchScreenKeyboard.Status.Visible)) {
                    _osk = TouchScreenKeyboard.Open(_value, TouchScreenKeyboardType.Default, autocorrection: true, multiline: false);
                }
            });
            panel.Add(_text);

            var buttons = new VisualElement { style = { flexDirection = FlexDirection.Row, justifyContent = Justify.SpaceAround } };
            buttons.Add(Button("Save", font, () => _done.TrySetResult(MapNoteEdit.Saved)));
            if (existing) {
                buttons.Add(Button("Delete", font, () => _done.TrySetResult(MapNoteEdit.Deleted)));
            }
            buttons.Add(Button("Cancel", font, () => _done.TrySetResult(MapNoteEdit.Cancelled)));
            panel.Add(buttons);

            viewport.Add(scrim);
            SetIcon(_icon);
            Refresh();
            return scrim;
        }

        private static Label Button(string caption, float font, Action click) {
            var b = new Label(caption) {
                name = "BakMapNote" + caption,
                pickingMode = PickingMode.Position,
                style = {
                    fontSize = font, color = new Color(0.98f, 0.94f, 0.84f), backgroundColor = new Color(0.30f, 0.22f, 0.14f),
                    paddingLeft = font * 0.8f, paddingRight = font * 0.8f, paddingTop = font * 0.2f, paddingBottom = font * 0.2f,
                    borderTopLeftRadius = 4, borderTopRightRadius = 4, borderBottomLeftRadius = 4, borderBottomRightRadius = 4,
                },
            };
            b.AddManipulator(new Clickable(click));
            return b;
        }

        private void SetIcon(MapNoteIcon icon) {
            _icon = icon;
            for (int i = 0; i < Icons.Length; i++) {
                Color c = Icons[i] == icon ? new Color(0.98f, 0.86f, 0.42f) : Color.clear;
                _iconButtons[i].style.borderTopColor = c;
                _iconButtons[i].style.borderBottomColor = c;
                _iconButtons[i].style.borderLeftColor = c;
                _iconButtons[i].style.borderRightColor = c;
            }
        }

        private void Refresh() => _text.text = _value + "_";

        private void PollKeyboard() {
            if (_osk == null) {
                return;
            }
            string typed = _osk.text ?? "";
            if (typed.Length > MapNote.MaxTextLength) {
                typed = typed.Substring(0, MapNote.MaxTextLength);
            }
            if (typed != _value) {
                _value = typed;
                Refresh();
            }
            if (_osk.status == TouchScreenKeyboard.Status.Done) {
                _osk = null;
                _done.TrySetResult(MapNoteEdit.Saved);
            } else if (_osk.status != TouchScreenKeyboard.Status.Visible) {
                _osk = null;
            }
        }

        // shortcut: the caret stays at the end (append and Backspace only), unlike the save screen's
        // selectable boxes; upgrade if players ask to edit mid-text.
        public bool WantsText => true;

        public bool OnDirection(NavDirection dir, bool ctrl) {
            int i = Array.IndexOf(Icons, _icon);
            if (dir == NavDirection.Up || dir == NavDirection.Previous) {
                SetIcon(Icons[(i + Icons.Length - 1) % Icons.Length]);
                return true;
            }
            if (dir == NavDirection.Down || dir == NavDirection.Next) {
                SetIcon(Icons[(i + 1) % Icons.Length]);
                return true;
            }
            return false;
        }

        public bool OnTab(bool shift) => OnDirection(shift ? NavDirection.Previous : NavDirection.Next, false);

        public void OnText(char c) {
            if (_value.Length < MapNote.MaxTextLength && !char.IsControl(c)) {
                _value += c;
                Refresh();
            }
        }

        public bool OnEdit(EditKey key) {
            if (key != EditKey.Backspace || _value.Length == 0) {
                return key == EditKey.Backspace;
            }
            _value = _value.Substring(0, _value.Length - 1);
            Refresh();
            return true;
        }

        public void OnSubmit() => _done.TrySetResult(MapNoteEdit.Saved);

        public void OnCancel() => _done.TrySetResult(MapNoteEdit.Cancelled);
    }
}
