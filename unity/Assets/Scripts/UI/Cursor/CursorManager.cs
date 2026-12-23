namespace BakAgain.UI.Cursor {
    using System.Collections.Generic;
    using BakAgain.CutScenes;       // IResourceCache
    using BakAgain.Graphics;        // CanonicalConversion, Canonical
    using BakAgain.UI.InputCore;    // IPointer
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Cursor;
    using UnityEngine;
    using UnityEngine.UIElements;
    using VContainer;

    /// <summary>Software mouse cursor drawn as a top-most UI Toolkit overlay in canonical
    /// (1600×1200) space. Follows the Input System pointer (screen→canonical), supports a
    /// programmatic keyboard warp via <see cref="CursorArbiter"/>, and swaps images by index
    /// from the active BMX set (POINTER / POINTERG).
    ///
    /// <para>Drawn in the same canonical space as the menus. A desktop player hands the same image to
    /// the system cursor instead (<see cref="UseSystemCursor"/>, TASK-1084). The per-image hotspot is the RE-derived
    /// SetPointerImage rule (index 0/1 → top-left; index ≥ 2 → centred), computed directly from the
    /// loaded sprite's size — no separate CursorSet JSON load needed.</para></summary>
    [RequireComponent(typeof(UIDocument))]
    public class CursorManager : MonoBehaviour, ICursorManager {
        [Inject] private IResourceCache _resources;
        private IPointer _pointer;

        [Inject]
        public void Construct(IPointer pointer) => _pointer = pointer;

        private readonly CursorArbiter _arbiter = new();
        private readonly Dictionary<string, (Sprite sprite, Vector2 hotspot)> _cache = new();

        // Built-in mirror of the code-named rows in generated/POINTER/cursor-map.json. Lets
        // Set(GameCursor) work without shipping cursor-map.json as an addressable.
        private static readonly Dictionary<GameCursor, (string file, int index)> SemanticMap = new() {
            { GameCursor.Arrow,   ("POINTER.BMX", 0) },
            { GameCursor.Wait,    ("POINTERG.BMX", 2) },
            { GameCursor.Examine, ("POINTERG.BMX", 3) },
        };

        private VisualElement _root;
        private VisualElement _cursorElement;
        private string _activeSetFile = "POINTER.BMX";
        private Vector2 _hotspot;
        private bool _hidden;

        public Vector2 CanonicalPosition => _arbiter.Position;

        /// <summary>
        /// The system cursor shows the pointer in a desktop player (TASK-1084, forum p=40). A drawn
        /// cursor moves once per rendered frame and trails the hand by the frames in flight; the
        /// system's moves at the mouse's own rate. The Editor keeps the drawn one (its Game view's
        /// warp origin differs, see <see cref="WarpTo"/>), and so does a phone, which has no pointer.
        /// </summary>
        internal static bool UseSystemCursor = !Application.isMobilePlatform && !Application.isEditor;

        /// <summary>
        /// Whether the shown image is a POINTERG word label ("Buy", "Shop", a name), which stays DRAWN
        /// even where <see cref="UseSystemCursor"/> holds (TASK-1133): at up to 320 canonical units wide
        /// it is far past what Windows shows as a hardware cursor, which drew it at the wrong size.
        /// Words only show over GDS scene hotspots, where a frame of lag costs no aim. 4-18 and 20-26
        /// are the labels; 0-3 and 19 are the pointer shapes (generated/POINTER/cursor-map.json).
        /// </summary>
        internal static bool IsWordLabel(string setFile, int index) =>
            setFile == "POINTERG.BMX" && index >= 4 && index != 19;

        // Whether the system cursor shows the current image (false: the drawn one does).
        private bool _systemShows;

        // What the pointer shows now, kept to rebuild the system cursor when the window is resized.
        private Sprite _shownSprite;
        private Texture2D _shownHiRes;
        private Texture2D _systemCursor;
        private float _systemCursorScale;

        private void Awake() {
            _root = GetComponent<UIDocument>().rootVisualElement;
            _root.pickingMode = PickingMode.Ignore;
            _cursorElement = new VisualElement {
                name = "software-cursor",
                pickingMode = PickingMode.Ignore,
                style = { position = Position.Absolute, width = 0, height = 0 }
            };
            _root.Add(_cursorElement);
            SelectSet("POINTER");   // sets the active BMX name only — no resource load
        }

        // No first load here: POINTER.BMX is the player's file, and before GameInitializationService
        // has mounted the game data every load failed with "No Location found for Key=POINTER.BMX#0".
        // GameInitializationService sets the arrow once resource management is up.

        public void SelectSet(string setName) => _activeSetFile = setName + ".BMX";

        public void SetByIndex(int index) {
            if (index < 0) index = 0; // SetPointerImage(-1) -> default arrow
            ApplyAsync(_activeSetFile, index).Forget();
        }

        public void Set(GameCursor cursor) {
            if (!SemanticMap.TryGetValue(cursor, out (string file, int index) row)) return;
            _activeSetFile = row.file;
            SetByIndex(row.index);
        }

        public bool IsHidden => _hidden;

        public void Hide() {
            _hidden = true;
            if (UseSystemCursor) UnityEngine.Cursor.visible = false;
            if (_cursorElement != null) _cursorElement.style.display = DisplayStyle.None;
        }

        public void Show() {
            _hidden = false;
            if (_systemShows) UnityEngine.Cursor.visible = true;
            if (_cursorElement != null) _cursorElement.style.display = DisplayStyle.Flex;
        }

        // Warps only the software cursor. We deliberately do NOT move the OS pointer
        // (Mouse.WarpCursorPosition): in the Editor its origin differs from Pointer.position's (Game
        // View vs OS desktop), so LateUpdate's read-back snapped the cursor to a wrong canonical point.
        // The accepted trade-off is that a physical mouse move after a keyboard warp reclaims the
        // pointer's position (CursorArbiter.OnPointerMoved) — the original game warped the hardware
        // cursor, but a software cursor decoupled from the OS pointer cannot without this hazard.
        // The system cursor is the pointer in a player, so there the warp moves it too.
        public void WarpTo(Vector2 canonicalPosition) {
            _arbiter.WarpTo(canonicalPosition);
            if (!UseSystemCursor || _pointer == null || _root?.panel == null) return;
            float scale = ScreenPixelsPerPanelUnit();
            if (scale <= 0f) return;
            Vector2 panelPoint = canonicalPosition + StageOrigin(FindActiveStage());
            _pointer.WarpOsPointer(
                new Vector2(panelPoint.x * scale, Screen.height - panelPoint.y * scale));
        }

        // The sword is shape 0 of both pointer sets; HiResSword is its Enhanced drawing (Enhanced/Stone).
        private const int SwordIndex = 0;
        private const string HiResSword = "sword-cursor";

        private async UniTaskVoid ApplyAsync(string setFile, int index) {
            if (_resources == null) {
                return; // called before [Inject] ran (see Start) — no-op rather than NRE
            }
            string key = $"{setFile}#{index}";
            if (!_cache.TryGetValue(key, out (Sprite sprite, Vector2 hotspot) entry)) {
                // A key the catalogue does not hold (no game path yet, or a test's isolated locators)
                // is not asked for: Addressables logs its InvalidKeyException as an error (TASK-1065).
                if (!_resources.Contains(key)) return;
                Sprite sprite = await _resources.GetOrLoadAsync<Sprite>(key);
                if (sprite == null) return;
                entry = (sprite, ComputeHotspot(index, sprite.DisplayWidth(), sprite.DisplayHeight()));
                _cache[key] = entry;
            }
            if (_cursorElement == null) return;
            // Enhanced draws the sword at three times the detail, over the original's own footprint and
            // hotspot (owner, 2026-11-01); the other shapes and Classic stay the original's.
            Texture2D hiRes = index == SwordIndex && BakAgain.Core.GameOptions.Enhanced
                ? BakAgain.UI.EnhancedArt.Texture(HiResSword) : null;
            _shownSprite = entry.sprite;
            _shownHiRes = hiRes;
            _hotspot = entry.hotspot;
            _systemShows = UseSystemCursor && !IsWordLabel(setFile, index);
            if (_systemShows) {
                _cursorElement.style.display = DisplayStyle.None;
                ApplySystemCursor();
                return;
            }
            // Hide the OS cursor only once ours can be drawn: the sprite comes from the original's
            // POINTER.BMX, which cannot load before a game path is set — hiding it in Awake left the
            // MetaMenu (where that path is chosen) with no cursor at all.
            UnityEngine.Cursor.visible = false;
            _cursorElement.style.backgroundImage = hiRes != null
                ? new StyleBackground(Background.FromTexture2D(hiRes)) : new StyleBackground(entry.sprite);
            _cursorElement.style.backgroundSize = hiRes != null
                ? new BackgroundSize(Length.Percent(100), Length.Percent(100)) : new StyleBackgroundSize(StyleKeyword.Null);
            _cursorElement.style.width = entry.sprite.DisplayWidth();
            _cursorElement.style.height = entry.sprite.DisplayHeight();
        }

        /// <summary>Screen pixels per panel unit: the size the drawn cursor would have on screen.</summary>
        private float ScreenPixelsPerPanelUnit() {
            if (_root?.panel == null || Screen.width <= 0) return 0f;
            float panelWidth = RuntimePanelUtils.ScreenToPanel(_root.panel, new Vector2(Screen.width, 0f)).x;
            return panelWidth > 0f ? Screen.width / panelWidth : 0f;
        }

        // The shown pointer at its on-screen size, as the system cursor.
        private void ApplySystemCursor() {
            float scale = ScreenPixelsPerPanelUnit();
            if (_shownSprite == null || scale <= 0f) return;
            int w = Mathf.Max(1, Mathf.RoundToInt(_shownSprite.DisplayWidth() * scale));
            int h = Mathf.Max(1, Mathf.RoundToInt(_shownSprite.DisplayHeight() * scale));
            Texture2D built = _shownHiRes != null
                ? BuildSystemCursor(_shownHiRes, new Rect(0, 0, _shownHiRes.width, _shownHiRes.height), w, h)
                : BuildSystemCursor(_shownSprite.texture, _shownSprite.textureRect, w, h);
            var hotspot = new Vector2(Mathf.Clamp(_hotspot.x * scale, 0, w - 1), Mathf.Clamp(_hotspot.y * scale, 0, h - 1));
            UnityEngine.Cursor.SetCursor(built, hotspot, CursorMode.Auto);
            UnityEngine.Cursor.visible = !_hidden;
            if (_systemCursor != null) Destroy(_systemCursor);
            _systemCursor = built;
            _systemCursorScale = scale;
        }

        /// <summary>
        /// <paramref name="rect"/> of <paramref name="source"/> (texture pixels) scaled to
        /// <paramref name="width"/> x <paramref name="height"/>, as SetCursor wants it: RGBA32, no mips.
        /// Through the GPU, so a texture that is not CPU-readable (an imported one) works too.
        /// Padded with clear pixels, right and below, to a square: Windows showed the 72x48 arrow
        /// squashed (GitHub #7).
        /// </summary>
        internal static Texture2D BuildSystemCursor(Texture source, Rect rect, int width, int height) {
            RenderTexture target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            try {
                var uvScale = new Vector2(rect.width / source.width, rect.height / source.height);
                var uvOffset = new Vector2(rect.x / source.width, rect.y / source.height);
                Graphics.Blit(source, target, uvScale, uvOffset);
                RenderTexture.active = target;
                int side = Mathf.Max(width, height);
                var cursor = new Texture2D(side, side, TextureFormat.RGBA32, mipChain: false) {
                    filterMode = FilterMode.Point,
                };
                cursor.SetPixels32(new Color32[side * side]);
                cursor.ReadPixels(new Rect(0, 0, width, height), 0, side - height); // rows run bottom-up
                cursor.Apply();
                return cursor;
            } finally {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        /// <summary>How far a hotspot's word stands off a finger, in panel units: a fingertip and the
        /// hand above it cover about this much of a phone held in landscape.</summary>
        private const float TouchWordClearance = 160f;

        /// <summary>
        /// Where a hotspot's word goes for a finger (TASK-926): centred above it, clear of the
        /// fingertip; below it when there is no room above; always inside <paramref name="bounds"/>.
        /// </summary>
        public static Vector2 TouchWordPosition(Vector2 finger, Vector2 size, Vector2 bounds) {
            float x = Mathf.Clamp(finger.x - size.x / 2f, 0f, Mathf.Max(0f, bounds.x - size.x));
            float y = finger.y - TouchWordClearance - size.y;
            if (y < 0f) y = Mathf.Min(finger.y + TouchWordClearance, Mathf.Max(0f, bounds.y - size.y));
            return new Vector2(x, y);
        }

        private VisualElement _touchWord, _touchWordInk;

        /// <summary>The plate under a touch word, in panel units (TASK-975). The words are POINTERG's
        /// blue letters, or a mod's cream ones, drawn for the mouse right under the pointer; a finger's
        /// word stands off on whatever the scene has there (sky, a dark wall, bright ground), so it sits
        /// on a dark plate with a tan rim: both inks read on it, and it reads on all of those. The mouse cursor stays plain.</summary>
        internal const float TouchWordPlatePadding = 12f, TouchWordRimWidth = 2f;
        internal static readonly Color TouchWordPlate = new(0.12f, 0.08f, 0.04f, 0.92f);
        internal static readonly Color TouchWordRim = new(0.62f, 0.49f, 0.29f, 1f);

        /// <inheritdoc/>
        public void ShowTouchWord(string setName, int index, Vector2 panelPosition) {
            ShowTouchWordAsync(setName + ".BMX", index, panelPosition).Forget();
        }

        /// <inheritdoc/>
        public void HideTouchWord() {
            _touchWordRequest++;
            if (_touchWord != null) _touchWord.style.display = DisplayStyle.None;
        }

        private int _touchWordRequest;

        private async UniTaskVoid ShowTouchWordAsync(string setFile, int index, Vector2 finger) {
            int request = ++_touchWordRequest;
            if (_resources == null || _root == null) return;
            string key = $"{setFile}#{index}";
            if (!_cache.TryGetValue(key, out (Sprite sprite, Vector2 hotspot) entry)) {
                // A key the catalogue does not hold (no game path yet, or a test's isolated locators)
                // is not asked for: Addressables logs its InvalidKeyException as an error (TASK-1065).
                if (!_resources.Contains(key)) return;
                Sprite sprite = await _resources.GetOrLoadAsync<Sprite>(key);
                if (sprite == null) return;
                entry = (sprite, ComputeHotspot(index, sprite.DisplayWidth(), sprite.DisplayHeight()));
                _cache[key] = entry;
            }
            if (request != _touchWordRequest) return; // hidden or moved on meanwhile
            PlaceTouchWord(entry.sprite, finger);
        }

        /// <summary>Puts <paramref name="word"/> on its plate, clear of <paramref name="finger"/>.</summary>
        internal VisualElement PlaceTouchWord(Sprite word, Vector2 finger) {
            if (_touchWord == null) {
                _touchWord = new VisualElement {
                    name = "touch-word", pickingMode = PickingMode.Ignore,
                    style = {
                        position = Position.Absolute, backgroundColor = TouchWordPlate,
                        paddingLeft = TouchWordPlatePadding, paddingRight = TouchWordPlatePadding,
                        paddingTop = TouchWordPlatePadding, paddingBottom = TouchWordPlatePadding,
                    },
                };
                _touchWord.style.borderLeftWidth = _touchWord.style.borderRightWidth =
                    _touchWord.style.borderTopWidth = _touchWord.style.borderBottomWidth = TouchWordRimWidth;
                _touchWord.style.borderLeftColor = _touchWord.style.borderRightColor =
                    _touchWord.style.borderTopColor = _touchWord.style.borderBottomColor = TouchWordRim;
                _touchWord.style.borderTopLeftRadius = _touchWord.style.borderTopRightRadius =
                    _touchWord.style.borderBottomLeftRadius = _touchWord.style.borderBottomRightRadius = 8f;
                _touchWordInk = new VisualElement { name = "touch-word-ink", pickingMode = PickingMode.Ignore };
                _touchWord.Add(_touchWordInk);
            }
            if (_touchWord.parent != _root) _root.Add(_touchWord);
            var ink = new Vector2(word.DisplayWidth(), word.DisplayHeight());
            Vector2 size = ink + Vector2.one * 2f * (TouchWordPlatePadding + TouchWordRimWidth);
            Vector2 at = TouchWordPosition(finger, size, _root.layout.size);
            _touchWordInk.style.backgroundImage = new StyleBackground(word);
            _touchWordInk.style.width = ink.x;
            _touchWordInk.style.height = ink.y;
            _touchWord.style.width = size.x;
            _touchWord.style.height = size.y;
            _touchWord.style.left = at.x;
            _touchWord.style.top = at.y;
            _touchWord.style.display = DisplayStyle.Flex;
            return _touchWord;
        }


        /// <summary>SetPointerImage (0x2abb7) hotspot rule: index 0/1 → top-left (0,0);
        /// index ≥ 2 → centred (w/2, h/2). Computed on the already-upscaled canonical sprite size,
        /// which equals the extractor's canonical hotspot.</summary>
        public static Vector2 ComputeHotspot(int index, float width, float height) =>
            index >= 2 ? new Vector2(width / 2f, height / 2f) : Vector2.zero;

        /// <summary>Top-left of the active <see cref="CanonicalStage"/> within the shared panel, in
        /// panel logical units — i.e. the pillarbox/letterbox margins under <c>Contain</c>, or
        /// (0,0) under a full-panel <c>Fill</c> stage. Read directly from the stage element's own
        /// resolved <see cref="VisualElement.worldBound"/> rather than recomputed from
        /// <see cref="Canonical.Width"/>/<see cref="Canonical.Height"/>, so this is correct for
        /// whatever frame/fit the active screen actually built its stage with. Zero until the first
        /// layout pass resolves, or if no stage exists yet (cursor parks at the panel origin for one
        /// frame, which is off-screen-safe).</summary>
        private static Vector2 StageOrigin(VisualElement stage) {
            if (stage == null) return Vector2.zero;
            Rect bounds = stage.worldBound;
            if (float.IsNaN(bounds.width) || float.IsNaN(bounds.height) || bounds.width <= 0f || bounds.height <= 0f) {
                return Vector2.zero;
            }
            return bounds.position;
        }

        // Finds the currently-active CanonicalStage anywhere under the shared panel (several
        // UIDocuments — background/menu/HUD/dialog — can each host their own stage-bearing
        // document root). More than one can be visible at once (e.g. a modal dialog, tier 10, over
        // a full-screen screen, tier 0) with DIFFERENT stages in DIFFERENT coordinate spaces — a
        // Fill dialog over a Contain screen — so which one the cursor must resolve against is
        // whichever is actually on top, not whichever a depth-first Q() over the whole panel
        // happens to reach first (unrelated to paint order; this was the bug).
        //
        // Unity inserts UIDocuments that share one PanelSettings as direct children of the panel's
        // own visualTree, already sorted ascending by sortingOrder with ties broken by
        // registration (enable) order — verified empirically on Unity 6000.4.6f1 (two
        // same-sortingOrder documents: the earlier-enabled one sorts first), which is an
        // implementation detail of UIElements' panel, not a documented contract: re-verify it on
        // a version bump. Consistent with the ordering
        // UnityProject/CLAUDE.md's tier table documents. That IS the panel's real paint order, so
        // walking panelTree's children from the end finds the topmost document first, and ties
        // resolve to whichever was registered last — matching real paint order, not an arbitrary
        // pick. A document that is attached but hidden via display:none must not win just because
        // of a stale high sortingOrder, hence the display checks below (an inactive/disabled
        // UIDocument is removed from panelTree entirely, so that case needs no separate check).
        private VisualElement FindActiveStage() {
            VisualElement panelTree = _root?.panel?.visualTree;
            if (panelTree == null) return null;
            for (int i = panelTree.childCount - 1; i >= 0; i--) {
                VisualElement documentRoot = panelTree[i];
                if (documentRoot.resolvedStyle.display == DisplayStyle.None) continue;
                VisualElement stage = CanonicalStage.Find(documentRoot);
                if (stage != null && stage.resolvedStyle.display != DisplayStyle.None) {
                    return stage;
                }
            }
            return null;
        }

        private void LateUpdate() {
            if (_hidden || _cursorElement == null || _pointer == null) return;
            PumpPointer(_pointer);
            if (_systemShows) {
                _cursorElement.style.display = DisplayStyle.None;
                // A resize changes the pointer's on-screen size, as it does the drawn one's.
                if (_shownSprite != null && !Mathf.Approximately(ScreenPixelsPerPanelUnit(), _systemCursorScale)) {
                    ApplySystemCursor();
                }
            }
        }

        // Test seam: no device reads, drives the arbiter from IPointer.
        internal void PumpPointer(IPointer pointer) {
            if (!pointer.IsPresent) {
                _cursorElement.style.display = DisplayStyle.None; // touch/none: no software cursor
                return;
            }
            _cursorElement.style.display = DisplayStyle.Flex;
            // The cursor element lives on the full-panel root (window origin), but its position is
            // authored in the active screen's own CanonicalStage space. Shift by the stage's actual
            // top-left so (0,0) lands on the stage's origin, not the window's left edge (else the
            // cursor sits a pillar-bar too far left). Read the stage's own resolved geometry rather
            // than assuming a fixed 1600×1200 frame, so this tracks whatever fit/frame the active
            // screen actually built its stage with (Contain at any size, or a full-panel Fill).
            VisualElement stage = FindActiveStage();
            // No visible stage (the Enhanced inventory hides its own, the full map is uGUI): place the
            // cursor in panel units, or it is drawn at screen pixels and misses the click (TASK-998).
            Vector2 canonicalPointer = stage == null && _root?.panel != null
                ? RuntimePanelUtils.ScreenToPanel(_root.panel,
                    new Vector2(pointer.ScreenPosition.x, Screen.height - pointer.ScreenPosition.y))
                : CanonicalConversion.ScreenToCanonical(
                    pointer.ScreenPosition, new Vector2(Screen.width, Screen.height), stage);
            _arbiter.OnPointerMoved(pointer.Delta, canonicalPointer);
            Vector2 draw = _arbiter.Position - _hotspot + StageOrigin(stage);
            _cursorElement.style.left = draw.x;
            _cursorElement.style.top = draw.y;
        }

        // Test hook: sets _cursorElement directly so PumpPointer can be exercised without Awake's
        // UIDocument/resource wiring.
        internal void SetCursorElementForTest(VisualElement element) => _cursorElement = element;

        // Test hook: exposes FindActiveStage's result directly, so a multi-stage test can assert
        // which VisualElement was chosen without reverse-engineering it from PumpPointer's draw math.
        internal VisualElement ResolveActiveStageForTest() => FindActiveStage();
    }
}
