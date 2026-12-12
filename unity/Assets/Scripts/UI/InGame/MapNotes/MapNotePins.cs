namespace BakAgain.UI.InGame.MapNotes {
    using System;
    using System.Collections.Generic;
    using BakAgain.World.Converters;
    using GameData.Resources.GameState;
    using GameData.Resources.Layout;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// The current zone's map notes as pins over the overhead map (TASK-873). Pointing at a pin shows its
    /// text; a click opens it. On touch the first tap shows the text and a second tap opens it.
    /// </summary>
    public sealed class MapNotePins {
        private readonly EnhancedMapLayout _layout;
        private readonly Action<MapNote> _open;
        private readonly VisualElement _host;
        private readonly Label _label;
        private readonly List<(MapNote Note, VisualElement Pin)> _pins = new();
        private MapNote _shown;

        public MapNotePins(VisualElement viewport, EnhancedMapLayout layout, Action<MapNote> open) {
            _layout = layout;
            _open = open;
            _host = new VisualElement {
                name = "BakMapNotes",
                pickingMode = PickingMode.Ignore,
                style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0, overflow = Overflow.Hidden },
            };
            _label = new Label {
                name = "BakMapNoteText",
                pickingMode = PickingMode.Ignore,
                style = {
                    position = Position.Absolute, display = DisplayStyle.None,
                    backgroundColor = new Color(0.08f, 0.07f, 0.06f, 0.85f), color = (Color)new Color32(219, 199, 121, 255),   // OPTIONS.PAL's parchment pen (TASK-1276)
                    paddingLeft = 6, paddingRight = 6, paddingTop = 2, paddingBottom = 2,
                    borderTopLeftRadius = 4, borderTopRightRadius = 4, borderBottomLeftRadius = 4, borderBottomRightRadius = 4,
                    whiteSpace = WhiteSpace.NoWrap,
                },
            };
            // Under the party marker, which must never be hidden by a note left where the party stands.
            VisualElement marker = viewport.Q("BakMapMarker");
            if (marker != null && marker.parent == viewport) {
                viewport.Insert(viewport.IndexOf(marker), _host);
            } else {
                viewport.Add(_host);
            }
            _host.Add(_label);
        }

        public int Count => _pins.Count;

        public void Detach() => _host.RemoveFromHierarchy();

        private bool _dirty;

        /// <summary>A note was edited in place (its icon or text): redraw on the next sync.</summary>
        public void Invalidate() => _dirty = true;

        /// <summary>Rebuilds the pins when the zone's notes changed and places them where the camera shows their spot.</summary>
        public void Sync(IReadOnlyList<MapNote> notes, int zone, Camera camera) {
            int wanted = 0;
            foreach (MapNote n in notes) {
                if (n.Zone == zone) {
                    wanted++;
                }
            }
            if (_dirty || wanted != _pins.Count || _pins.Exists(p => p.Note.Zone != zone || !Contains(notes, p.Note))) {
                Rebuild(notes, zone);
            }
            Rect r = _host.contentRect;
            float size = _layout.NotePinSizeFraction * r.height;
            foreach ((MapNote note, VisualElement pin) in _pins) {
                Vector3 v = camera.WorldToViewportPoint(BakCoordinateConverter.ConvertPosition(note.X, note.Y, 0));
                bool onView = v.z > 0f && v.x >= 0f && v.x <= 1f && v.y >= 0f && v.y <= 1f;
                pin.style.display = onView ? DisplayStyle.Flex : DisplayStyle.None;
                pin.style.width = size;
                pin.style.height = size;
                pin.style.left = v.x * r.width - size / 2f;
                pin.style.top = (1f - v.y) * r.height - size / 2f;
                if (note == _shown) {
                    _label.text = note.Text;
                    _label.style.fontSize = _layout.NoteFontFraction * r.height;
                    _label.style.left = v.x * r.width + size / 2f;
                    _label.style.top = (1f - v.y) * r.height - size / 2f;
                    _label.style.display = onView && note.Text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                }
            }
            if (_shown != null && !Contains(notes, _shown)) {
                Show(null);
            }
        }

        private static bool Contains(IReadOnlyList<MapNote> notes, MapNote note) {
            foreach (MapNote n in notes) {
                if (n == note) {
                    return true;
                }
            }
            return false;
        }

        private void Rebuild(IReadOnlyList<MapNote> notes, int zone) {
            _dirty = false;
            foreach ((_, VisualElement pin) in _pins) {
                pin.RemoveFromHierarchy();
            }
            _pins.Clear();
            foreach (MapNote note in notes) {
                if (note.Zone != zone) {
                    continue;
                }
                var pin = new VisualElement { name = "BakMapNotePin", pickingMode = PickingMode.Position, style = { position = Position.Absolute } };
                pin.style.backgroundImage = new StyleBackground(MapNoteIcons.Texture(note.Icon));
                MapNote n = note;
                pin.RegisterCallback<PointerEnterEvent>(e => {
                    if (e.pointerType == UnityEngine.UIElements.PointerType.mouse) {
                        Show(n);
                    }
                });
                pin.RegisterCallback<PointerLeaveEvent>(e => {
                    if (e.pointerType == UnityEngine.UIElements.PointerType.mouse && _shown == n) {
                        Show(null);
                    }
                });
                // Down, not up: the map's gesture surface underneath must not start a drag from a pin.
                pin.RegisterCallback<PointerDownEvent>(e => {
                    e.StopPropagation();
                    if (e.pointerType != UnityEngine.UIElements.PointerType.mouse && _shown != n) {
                        Show(n);
                        return;
                    }
                    Show(null);
                    _open(n);
                });
                _host.Insert(0, pin);
                _pins.Add((n, pin));
            }
        }

        private void Show(MapNote note) {
            _shown = note;
            if (note == null) {
                _label.style.display = DisplayStyle.None;
            }
        }
    }
}
