namespace BakAgain.UI.InGame {
    using BakAgain.Core;
    using GameData.Resources.Data;
    using GameData.Resources.GameState;
    using BakAgain.UI;
    using BakAgain.World;
    using BakAgain.ResourceManagement;
    using BakAgain.ResourceManagement.Loaders;
    using BakAgain.UI.InputCore;
    using Cysharp.Threading.Tasks;
    using UnityEngine;
    using UnityEngine.UIElements;
    using VContainer;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    /// <summary>
    /// Travel-mode action dispatcher — the Unity counterpart of the original
    /// <c>MainGameLoop</c> input switch (KRONDOR.EXE @ 0x6c1da). Lives on the same
    /// GameObject as a <see cref="ResourceManagement.Loaders.UserInterfaceLoader"/> pointed
    /// at <c>REQ_MAIN.DAT</c> (with <c>renderImageAndClickAreas</c> enabled): the loader
    /// builds the button/click-area hotspots and routes left-clicks to
    /// <see cref="PrimaryAction"/> and right-clicks to <see cref="SecondaryAction"/>.
    ///
    /// <para>The ActionIds come straight from <c>req_main.dat</c> and equal the DOS
    /// arrow-key scancodes for movement (0x48/0x50/0x4B/0x4D). Right-click shows the
    /// per-button help text (DDX 223–232, same ids the original passed to
    /// <c>dialog_Show</c>). Left-clicks dispatch in
    /// <see cref="PrimaryAction"/> to movement, follow-road, map, cast, bookmark and encamp.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class InGameScreen : MonoBehaviour, BakAgain.UI.Navigation.IScreen, IActionHandler, IMenuStateProvider {
        // req_main.dat ActionIds (verified against generated/REQ/REQ_MAIN.json and the
        // MainGameLoop jumptable). Movement ids double as DOS arrow-key scancodes.
        private const int ActionMoveForward = 72;   // 0x48 Up
        private const int ActionMoveBackward = 80;  // 0x50 Down
        private const int ActionTurnLeft = 75;      // 0x4B Left
        private const int ActionTurnRight = 77;     // 0x4D Right
        private const int ActionFollowRoad = 19;    // Toggle
        private const int ActionMap = 50;           // overhead/full map
        private const int ActionFullMap = 0x21;     // F — no button; see PrimaryAction
        private const int ActionCastSpell = 46;
        private const int ActionBookmark = 48;      // quick-save bookmark
        private const int ActionEncamp = 18;
        private const int ActionOptions = 24;       // options / main menu
        private const int ActionPartyMember1 = 2;   // portrait click areas
        private const int ActionPartyMember2 = 3;
        private const int ActionPartyMember3 = 4;
        private const int ActionWorldViewport = 192; // click in the 3D view

        private ILogger _logger;
        private IDialogManager _dialogManager;
        private InGameMenu _inGameMenu;
        private CampMenu _campMenu;
        private BakAgain.UI.Spells.CastScreen _castScreen;
        private BakAgain.UI.Spells.FieldSpellCaster _fieldSpells;
        private BakAgain.World.WorldLightingService _lighting;
        private BakAgain.World.Scenes.LocationScenePlayer _locations;
        private GameSession _gameSession;
        private BakAgain.Core.Services.SaveGameService _saveGameService;
        private BakAgain.Core.Services.GameClock _clock;
        private BakAgain.World.PartyMovement _movement;
        private UIDocument _document;
        private IResourceProviderService _resources;
        private UserInterfaceLoader _loader;
        private PartyHeadsView _partyHeads;
        private IWorldViewport _worldViewport;
        private WorldViewportView _worldView;
        // Enhanced full-screen (spec 2026-10-08 §2): one adapter for the view AND the picker. Its
        // Active is the state the view was last hosted in, not the wanted one, so a click can never
        // map through a rect the world is not (yet) drawn in; Update flips both together.
        private FullScreenViewport _fullScreen;
        private bool _fullScreenShown;
        // Enhanced full-screen travel's HUD: the REQ_MAIN elements moved around the window (spec §3).
        private readonly GameData.Resources.Layout.EnhancedTravelLayout _enhancedLayout = new();
        private EnhancedHudLayout _hud;

        /// <summary>The painted backdrop element, while a fight that has one is running.</summary>
        private VisualElement _combatBackdrop;

        /// <summary>Name of that element, so a rebuild replaces it rather than stacking.</summary>
        private const string CombatBackdropName = "BakCombatBackdrop";

        /// <summary>
        /// Covers the world viewport with a painted backdrop for the one fight that has one.
        /// </summary>
        /// <param name="imageAddress">The image, or null/empty to go back to the world.</param>
        /// <remarks>
        /// <b>OVER the viewport, not instead of it</b> — which is what the original does.
        /// <c>combat_captureArenaBackdrop</c> renders the whole world into the buffer that becomes
        /// the fight's backdrop and only then blits <c>fcombat.scx</c> over the lot (0x2227d), so
        /// the world render still happens and is simply not seen. Ours keeps rendering for the same
        /// reason: the arena camera, the depth sort and the combatant sprites all carry on, and only
        /// the ground behind them is replaced. See
        /// <see cref="GameData.Resources.Combat.CombatBackdrop"/>.
        ///
        /// <para>Idempotent: the arena redraws on every turn and hands this over each time.</para>
        /// </remarks>
        public void SetCombatBackdrop(string imageAddress) {
            if (string.IsNullOrEmpty(imageAddress)) {
                _combatBackdrop?.RemoveFromHierarchy();
                _combatBackdrop = null;

                return;
            }

            if (_combatBackdrop != null) {
                return;   // already up for this fight
            }

            VisualElement viewport = _worldView?.Element;
            if (viewport == null) {
                _logger?.LogWarning(
                    "Combat backdrop {Image} has no viewport to cover; the fight shows the world.",
                    imageAddress);

                return;
            }

            // *** A CLIP, THEN A FULL-SCREEN IMAGE INSIDE IT. *** See the remark above: the image
            // is a whole 1600x1200 screen, so it must sit where it would on the screen and be
            // CROPPED by the viewport — not squashed into the viewport's own 1470x606.
            _combatBackdrop = new VisualElement {
                name = CombatBackdropName,
                pickingMode = PickingMode.Ignore,   // the viewport under it still takes clicks
                style = {
                    position = Position.Absolute,
                    left = 0, top = 0, right = 0, bottom = 0,
                    overflow = Overflow.Hidden,
                },
            };
            var image = new VisualElement {
                pickingMode = PickingMode.Ignore,
                style = { position = Position.Absolute },
            };
            _combatBackdrop.Add(image);
            viewport.Add(_combatBackdrop);
            LoadCombatBackdropAsync(imageAddress, _combatBackdrop, image).Forget();
        }

        /// <summary>
        /// Loads the image and places it where it would be on a full screen.
        /// </summary>
        /// <remarks>
        /// <b>The offset is MEASURED, not written down.</b> The viewport's own rect comes from
        /// REQ_MAIN, so the distance from the canonical stage's corner to the viewport's is whatever
        /// the data says; taking it from the resolved layout keeps the one copy of those numbers in
        /// the REQ where it belongs. Measured after the await, by which point the panel has laid out.
        /// </remarks>
        private async Cysharp.Threading.Tasks.UniTaskVoid LoadCombatBackdropAsync(
            string imageAddress, VisualElement clip, VisualElement image) {
            Sprite sprite = await _resources.LoadAssetAsync<Sprite>(imageAddress, owner: this);
            if (sprite == null) {
                _logger?.LogWarning("Combat backdrop {Image} did not load.", imageAddress);

                return;
            }

            // The fight may have ended while it loaded — then this is already detached and painting
            // it would put the image on nothing.
            if (clip.panel == null) {
                return;
            }

            VisualElement stage = BakAgain.UI.CanonicalStage.Find(_document?.rootVisualElement);
            Rect stageBox = stage?.worldBound ?? clip.worldBound;
            Rect clipBox = clip.worldBound;
            float scale = stageBox.width > 0 ? stageBox.width / BakAgain.Graphics.Canonical.Width : 1f;

            image.style.left = stageBox.x - clipBox.x;
            image.style.top = stageBox.y - clipBox.y;
            image.style.width = BakAgain.Graphics.Canonical.Width * scale;
            image.style.height = BakAgain.Graphics.Canonical.Height * scale;
            image.style.backgroundImage = new StyleBackground(sprite);
        }
        private CompassView _compass;
        // The arena's own frame, shown only in a fight -- see BuildCombatFrame.
        public const string CombatFrameAddress = "CFRAME.SCX";
        private VisualElement _combatFrame;
        private VisualElement[] _compassArrows = System.Array.Empty<VisualElement>();
        private bool _combatChromeShown;
        private SpellEffectCaptionView _effectCaption;
        private BakAgain.UI.Combat.HudParchmentPanelView _combatPanel;
        private WorldInteractionController _interaction;
        private BakAgain.UI.Inventory.InventoryMenu _inventoryMenu;
        private BakAgain.UI.Character.CharacterSheetScreen _characterSheet;
        private BakAgain.UI.Navigation.IScreenNavigator _navigator;
        private BakAgain.UI.Puzzle.PuzzleService _puzzles;
        private BakAgain.World.DoorVisualService _doorVisuals;
        private OverheadMapScreen _overheadMap;
        private IPointer _pointer;
        private IGameplayInput _gameplay;
        private ClassicMovementDriver _movementDriver;
        private MouseLookDriver _look;
        private CombatCameraInput _combatCamera;
        private readonly GameData.Resources.Layout.EnhancedCombatLayout _combatLayout = new();
        private BakAgain.UI.Combat.Enhanced.EnhancedCombatHudHost _combatHud;
        private System.Func<int, BakAgain.UI.Combat.Enhanced.CombatHudModel> _combatHudModel;
        private System.Func<object> _combatTurn;
        private System.Func<VisualElement> _classicCombatMenu;
        private System.Func<BakAgain.UI.InputCore.MenuLayerHost> _classicCombatNav;
        private BakAgain.UI.InputCore.MenuLayerHost _enhancedNavHost;
        private BakAgain.UI.InputCore.IInputLayer _enhancedNavLayer;
        private System.Func<int, string> _combatStoneImage;
        private System.Action _resetArenaView;
        private System.Func<BakAgain.UI.Combat.Enhanced.ICombatHud, bool,
            BakAgain.UI.Combat.Enhanced.EnhancedCombatController> _combatControllerFor;
        private BakAgain.UI.Combat.Enhanced.EnhancedCombatController _combatController;
        private ((int Column, int Row)? Cell, (int RosterSlot, bool PartyMember)? Who) _boardHover;
        private EnhancedTouchHold _enhancedHold;

        /// <summary>
        /// Enhanced combat's HUD (TASK-972): the model of the fight as it stands (given how many log
        /// lines to carry), what identifies the current turn, the Classic menu's document root it
        /// replaces, a stone's image address by COMBAT.DAT action id (-1 = the bare stone) and the
        /// camera's quarter turn and reset. Set with the other combat seams.
        /// </summary>
        internal void SetEnhancedCombatSeams(System.Func<int, BakAgain.UI.Combat.Enhanced.CombatHudModel> model,
            System.Func<object> turn, System.Func<VisualElement> classicMenu, System.Func<int, string> stoneImage,
            System.Action resetView = null,
            System.Func<BakAgain.UI.Combat.Enhanced.ICombatHud, bool,
                BakAgain.UI.Combat.Enhanced.EnhancedCombatController> controller = null,
            System.Func<BakAgain.UI.InputCore.MenuLayerHost> classicMenuNav = null) {
            _classicCombatNav = classicMenuNav;
            _combatControllerFor = controller;
            _combatHudModel = model;
            _combatTurn = turn;
            _classicCombatMenu = classicMenu;
            _combatStoneImage = stoneImage;
            _resetArenaView = resetView;
        }

        /// <summary>Test seam: the Enhanced combat HUD's host, once the content is attached.</summary>
        internal BakAgain.UI.Combat.Enhanced.EnhancedCombatHudHost CombatHudHost {
            get => _combatHud;
            set => _combatHud = value;   // tests: a host without the HUD's content
        }

        /// <summary>Test seam: the Enhanced combat controller the clicks go to.</summary>
        internal BakAgain.UI.Combat.Enhanced.EnhancedCombatController CombatController {
            get => _combatController;
            set => _combatController = value;
        }

        /// <summary>Tests choose the HUD: true = phone, false = desktop, null = by platform.</summary>
        internal static bool? PhoneHudOverride { get; set; }
        private bool _lookCursorHidden;
        private TravelLayerHost _travelHost;

        // A click on a LIVE combatant while target selection is armed: the fight owns what a click
        // on the arena means, the travel screen owns the viewport it lands in.
        private System.Action<int, bool, bool> _hotspotTarget;

        internal void SetCombatTargetSeam(System.Action<int, bool, bool> target) =>
            _hotspotTarget = target;

        /// <summary>Who stands on the cell under a world point — the arena's own pick.</summary>
        /// <remarks>
        /// Handed over beside the target seam because the two are one gesture: this says WHICH
        /// combatant a point names, that one acts on it. Null outside a fight, which is when
        /// nothing can be targeted anyway.
        /// </remarks>
        private System.Func<UnityEngine.Vector3, (int RosterSlot, bool PartyMember)?>
            _combatantAtPoint;

        private System.Func<Vector3, (int Column, int Row)?> _cellAtPoint;
        private System.Action<(int Column, int Row)?, bool> _setCursorCell;
        private System.Func<int, int, Vector3?> _cellWorld;
        private System.Func<(int Column, int Row)?> _actingCell;
        private System.Func<bool> _awaitingTarget;

        // Touch aids: the arena cell under a floor point, and the ring on the cell a first tap chose.
        internal void SetCombatCellSeams(System.Func<Vector3, (int Column, int Row)?> cellAt,
            System.Action<(int Column, int Row)?, bool> setCursorCell,
            System.Func<int, int, Vector3?> cellWorld, System.Func<(int Column, int Row)?> actingCell,
            System.Func<bool> awaitingTarget, System.Func<int, int, bool> castAcceptedAt = null,
            System.Func<int, int, bool> moveAcceptedAt = null) {
            _castAcceptedAt = castAcceptedAt;
            _moveAcceptedAt = moveAcceptedAt;
            _cellAtPoint = cellAt;
            _setCursorCell = setCursorCell;
            _cellWorld = cellWorld;
            _actingCell = actingCell;
            _awaitingTarget = awaitingTarget;
        }

        internal void SetCombatantAtPointSeam(
            System.Func<UnityEngine.Vector3, (int RosterSlot, bool PartyMember)?> at) =>
            _combatantAtPoint = at;

        // Work the world loop owes once per iteration, handed in by whoever owns game flow. This
        // Update IS the world loop — the ambient driver and the pit drop are already ticked here
        // "where the original ticks it" — so a job that the original does at the top of a
        // MainGameLoop pass belongs in the same place rather than in a listener somewhere else.
        private System.Action _worldLoopPump;

        /// <summary>
        /// Work the world loop owes once per iteration, run by the screen's own frame update.
        /// </summary>
        /// <remarks>
        /// <b>This screen's update IS the world loop</b> — it is already where the ambient-sound
        /// driver and the pit drop are ticked, "where the original ticks it". Flow hands in the jobs
        /// it needs noticed there rather than the screen learning about them: the first is the
        /// chapter transition, which a dialog requests by writing a flag and the original's
        /// <c>MainGameLoop</c> acts on at the top of its next pass.
        ///
        /// <para><b>A flag, not an event, and deliberately.</b> Raising the transition the moment the
        /// dialog writes the flag runs it INSIDE that dialog — and <c>GameFlow.RunExclusive</c> drops
        /// a call while it is busy, so the transition would either vanish or tear the world down
        /// under a live dialog. Noticing it a frame later is both simpler and what the original
        /// does.</para>
        /// </remarks>
        public void SetWorldLoopSeam(System.Action pump) => _worldLoopPump = pump;

        // A click on the arena FLOOR — a tile rather than a thing. Set beside the target seam and
        // drained by the same owner: the fight decides whether a tile means anything right now.
        private System.Action<UnityEngine.Vector3> _hotspotGround;

        internal void SetCombatGroundSeam(System.Action<UnityEngine.Vector3> ground) =>
            _hotspotGround = ground;

        // What the SHOOT menu's parchment should say for the combatant under the cursor, or null
        // when the menu is not up. Set beside the click seams and for the same reason: the fight
        // owns what is on the panel, the travel screen owns the viewport the cursor is hovering.
        private System.Func<int, bool,
                (System.Collections.Generic.IReadOnlyList<GameData.Resources.Combat.HudPanelLine> Lines,
                 System.Collections.Generic.IReadOnlyList<GameData.Resources.Combat.HudPanelRule> Rules)>
            _combatPanelContent;

        internal void SetCombatPanelSeam(
            System.Func<int, bool,
                (System.Collections.Generic.IReadOnlyList<GameData.Resources.Combat.HudPanelLine> Lines,
                 System.Collections.Generic.IReadOnlyList<GameData.Resources.Combat.HudPanelRule> Rules)>
                content) =>
            _combatPanelContent = content;

        // Whether a fight is running. Asked live rather than latched: the seams above are set once
        // per fight and outlive it, so a latched flag would still read true after the last enemy fell.
        private System.Func<bool> _inCombat;

        internal void SetInCombatPredicate(System.Func<bool> inCombat) => _inCombat = inCombat;

        /// <summary>Whether the arena is still on screen, which outlasts the fight: its outcome line and the fade
        /// out show it after <c>Combat.Leave</c> (forum p=54).</summary>
        internal void SetArenaShownPredicate(System.Func<bool> arenaShown) => _arenaShown = arenaShown;

        /// <summary>Whether the arena is playing an attack (a walk, a swing, a flight); the Enhanced HUD holds its picture.</summary>
        internal void SetArenaBusyPredicate(System.Func<bool> arenaBusy) => _arenaBusy = arenaBusy;

        private System.Func<bool> _arenaBusy;

        private System.Func<bool> _arenaShown;

        // Whether the fight's first turn has been handed out (HotspotService.FightUnderWay); null = yes.
        private System.Func<bool> _fightUnderWay;

        internal void SetFightUnderWayPredicate(System.Func<bool> underWay) => _fightUnderWay = underWay;

        // As AFightIsRunning: the world's own answer until the fight's seams are handed over (the first
        // fight's entry line plays before its arena is drawn); with no world at all (tests), under way.
        private bool FightUnderWay() =>
            _fightUnderWay != null
                ? _fightUnderWay()
                : World?.FightUnderWay ?? true;
        private Camera _pendingCamera;
        private float _fadeSeconds = 0.15f;

        // FollowRoad is a latching toggle in the original (the road overlay turns on/off).
        // Tracked here so the loader's Toggle icon reflects state via IMenuStateProvider.
        private bool _visible;

        public bool IsVisible => _visible;

        /// <summary>
        /// The button was down when this screen came back: the press belongs to the screen above,
        /// which closed on it (the cast screen commits on the press and pops in that frame).
        /// </summary>
        /// <remarks>
        /// The popped screen's press then reached this freshly built viewport, and its release
        /// clicked the arena: River Song summoned on the cell under the spell's symbol (TASK-935).
        /// The original returns from its cast screen to stateA 4 and asks for the target
        /// (combat_arena_show_message_by_id @0x61f79); driven on dir.G01 SAVE04, the click on the symbol placed nothing.
        /// Its menu acts on a release only for a press anchored on that entry (menu_resolveHoverAndClick @0x2c97f).
        /// </remarks>
        private bool _pressFromAbove;

        private int _revealFrame = -1;

        internal void NoteRevealUnderAPress() {
            _revealFrame = Time.frameCount;
            _pressFromAbove = _pointer != null && (_pointer.Primary.IsDown || _pointer.Primary.PressedThisFrame);
        }

        /// <summary>Whether a viewport click is this screen's; false once for the carried-over press.</summary>
        internal bool TakesViewportClick() {
            if (!_pressFromAbove) {
                return true;
            }
            _pressFromAbove = false;
            return false;
        }

        private void Awake() {
            _logger = LogManager.LoggerFactory.CreateLogger<InGameScreen>();
            _document = GetComponent<UIDocument>();
            _loader = GetComponent<UserInterfaceLoader>();
            _travelHost = GetComponent<TravelLayerHost>();
            // Start hidden; InGameState drives Show()/Hide(). Disabling the GameObject keeps
            // the sibling UserInterfaceLoader from building REQ_MAIN before the world is up.
            gameObject.SetActive(false);
        }

        [Inject]
        public void Construct(IDialogManager dialogManager, GameSession gameSession,
            IResourceProviderService resources, IWorldViewport worldViewport,
            InGameMenu inGameMenu,
            BakAgain.UI.Inventory.InventoryMenu inventoryMenu, CampMenu campMenu,
            BakAgain.UI.Character.CharacterSheetScreen characterSheet,
            BakAgain.UI.Spells.CastScreen castScreen,
            BakAgain.UI.Spells.FieldSpellCaster fieldSpells,
            BakAgain.World.WorldLightingService lighting,
            BakAgain.World.Scenes.LocationScenePlayer locations,
            BakAgain.UI.Navigation.IScreenNavigator navigator, IPointer pointer,
            IGameplayInput gameplay, BakAgain.UI.Puzzle.PuzzleService puzzles,
            BakAgain.World.DoorVisualService doorVisuals,
            BakAgain.Core.Services.SaveGameService saveGameService,
            BakAgain.Core.Services.GameClock clock,
            OverheadMapScreen overheadMap = null,
            VContainer.IObjectResolver resolver = null) {
            _dialogManager = dialogManager;
            _gameSession = gameSession;
            _resolver = resolver;
            _world = null;
            _saveGameService = saveGameService;
            _clock = clock;
            _resources = resources;
            _worldViewport = worldViewport;
            _inGameMenu = inGameMenu;
            _inventoryMenu = inventoryMenu;
            _characterSheet = characterSheet;
            _campMenu = campMenu;
            _castScreen = castScreen;
            _fieldSpells = fieldSpells;
            _lighting = lighting;
            _locations = locations;
            // Subscribed once, here rather than per push: the screen is a singleton and the cast is
            // the world's business, not the screen's — which is why it reports a choice instead of
            // acting on one.
            if (_castScreen != null) {
                _castScreen.Committed -= OnSpellCommitted;
                _castScreen.Committed += OnSpellCommitted;
            }
            _navigator = navigator;
            _pointer = pointer;
            _gameplay = gameplay;
            _puzzles = puzzles;
            _doorVisuals = doorVisuals;
            _overheadMap = overheadMap;
        }

        /// <summary>Provide the movement controller; nav buttons/keys drive it. Call before showing.</summary>
        public void SetMovement(BakAgain.World.PartyMovement movement) {
            _movement = movement;
            _movementDriver = new ClassicMovementDriver(_document, movement, _gameplay, _pointer,
                continuous: () => GameOptions.IsOn(EnhancedFeature.ContinuousMovement));
            _look = new MouseLookDriver(_pointer, _enhancedLayout);
            _combatCamera = new CombatCameraInput(_pointer, _enhancedLayout, _combatLayout);
            // The world arrives after the REQ is built, so the button's first honest state is here.
            RefreshFollowRoadButton();
        }

        /// <summary>
        /// Float a combat number over a point in the world — <c>drawFloatingCombatNumber</c>
        /// (drawFloatingCombatNumber @0x5d6dd): its top 5 px above the sprite's top, centred, clamped inside the view, one pen a
        /// frame for <paramref name="pens"/>.Count combat frames, then gone.
        /// </summary>
        /// <param name="pens">The colour on each frame — the original walks the pen with the
        /// countdown (<c>0x88 - frames</c>), so the number shifts shade as it fades.</param>
        public void FloatText(System.Func<Vector3> world, string text, System.Collections.Generic.IReadOnlyList<Color> pens) {
            VisualElement viewport = _worldView?.Element;
            if (viewport == null || _pendingCamera == null || pens == null || pens.Count == 0) {
                return;
            }
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.style.position = Position.Absolute;
            GameFontText.Apply(label);
            viewport.Add(label);
            FloatTextAsync(label, viewport, world, pens).Forget();
        }

        private async UniTaskVoid FloatTextAsync(Label label, VisualElement viewport, System.Func<Vector3> world,
            System.Collections.Generic.IReadOnlyList<Color> pens) {
            float frame = (float)GameData.Resources.Combat.SpellVisuals.FrameSeconds;
            foreach (Color pen in pens) {
                Camera cam = _pendingCamera;
                if (cam == null || label.panel == null) {
                    break;
                }
                // Re-read every frame: the number follows a falling body (drawFloatingCombatNumber @0x5d6dd; TASK-1100).
                Vector3 vp = cam.WorldToViewportPoint(world());
                Rect r = viewport.contentRect;
                float x = FloatLeft(vp.x, r.width, label.resolvedStyle.width,
                    label.MeasureTextSize(label.text, 0f, VisualElement.MeasureMode.Undefined, 0f,
                        VisualElement.MeasureMode.Undefined).x);
                // The TEXT TOP sits 5 VGA rows above the sprite's top (`y = scrY - 5`), so the number
                // overlaps the head; clamped 2 rows inside the view and 12 above its bottom.
                float row = GameData.Resources.Layout.OriginalPixel.Height;
                float y = Mathf.Clamp((1f - vp.y) * r.height - 5 * row, 2 * row, r.height - 12 * row);
                label.style.left = x;
                label.style.top = y;
                label.style.color = pen;
                await UniTask.Delay(System.TimeSpan.FromSeconds(frame));
            }
            label.RemoveFromHierarchy();
        }

        /// <summary>
        /// Where a floating number's left edge goes: centred on the projected x, kept 2 px inside the
        /// view. The label is placed in the frame it is created, before layout, when its width reads
        /// NaN — then its measured text width stands in, or NaN would carry into left (TASK-117).
        /// </summary>
        internal static float FloatLeft(float viewportX, float viewWidth, float laidOutWidth, float measured) {
            float w = float.IsNaN(laidOutWidth) ? measured : laidOutWidth;
            return Mathf.Clamp(viewportX * viewWidth - w / 2f, 2f, Mathf.Max(2f, viewWidth - w - 2f));
        }

        /// <summary>Provide the camera that renders the 3D world into the viewport. Call before showing.</summary>
        public void SetWorldCamera(Camera worldCamera) {
            _pendingCamera = worldCamera;
            _worldView?.SetWorldCamera(worldCamera);
        }

        public UniTask ShowAsync() => ShowAsync(fade: true);

        public UniTask HideAsync() => HideAsync(fade: true);

        public async UniTask ShowAsync(bool fade) {
            // *** A SCREEN RAISED OVER A LOCATION CLOSES ONTO THE LOCATION (TASK-923). *** A location
            // is not on the navigator's stack, so this HUD is what a raised screen's pop reveals. The
            // original returns to the town: its refresh repaints the picture and the description
            // under the fade (GDS_RunScene @0x4de9d), with no travel screen in between.
            if (_locations?.RaisedOver is { } location) {
                await location.RevealAsync();
                return;
            }
            if (_visible) {
                return;
            }
            _visible = true;
            NoteRevealUnderAPress();
            gameObject.SetActive(true); // triggers BackgroundImageLoader + UserInterfaceLoader OnEnable
            VisualElement root = _document != null ? _document.rootVisualElement : null;
            if (root == null) {
                _logger.LogError("InGameScreen requires a UIDocument with a root visual element.");
                return;
            }
            root.style.opacity = 0f;
            BuildContent();
            _logger.LogInformation("InGameScreen shown (zone {Zone}).", _gameSession?.CurrentZone);
            await FadeRootAsync(root, fade ? 0f : 1f, 1f);
        }

        public async UniTask HideAsync(bool fade) {
            // ...and its push takes the location's description and sign down, under the transition.
            if (_locations?.RaisedOver is { } location) {
                location.Cover();
            }
            if (!_visible) {
                // *** THE FLAG GOES FALSE BEFORE THE SCREEN DOES. *** _visible is cleared below
                // before the fade is awaited, and only the line after it deactivates the
                // GameObject — so "not visible" and "not on screen" are not the same thing, and a
                // HUD left active here paints over whatever replaced it. Returning on the flag
                // alone made that unrecoverable: the location's HideTravelScreenAsync asks this to
                // go down and nothing happened, so REQ_MAIN's button cluster stayed over the
                // location description (TASK-620; measured in Romney 2026-09-23 as
                // active=True IsVisible=False).
                if (this != null && gameObject.activeSelf) {
                    _logger?.LogWarning("InGameScreen was hidden but still active; forcing it down "
                        + "(TASK-620).");
                    TeardownContent();
                    gameObject.SetActive(false);
                }
                return;
            }
            _visible = false;
            VisualElement root = _document != null ? _document.rootVisualElement : null;
            if (root != null && fade) {
                await FadeRootAsync(root, 1f, 0f);
            }
            TeardownContent();
            gameObject.SetActive(false);
            _logger.LogInformation("InGameScreen hidden.");
        }

        // Attach the world view, compass, and heads once the REQ panel is built (reconcile against
        // IsBuilt AND subscribe to Built — the cached build can fire before we subscribe).
        private void BuildContent() {
            if (_loader == null || _worldView != null) {
                return;
            }
            if (_loader.IsBuilt) {
                AttachContent();
                RefreshCastButton();
                // *** BOTH BUTTONS, ON BOTH BRANCHES. *** OnLoaderBuilt below refreshes the pair;
                // this arm refreshed only the cast button, so on the normal path — the REQ already
                // built by the time the HUD shows — follow-road was never given its first state at
                // all. Measured live: _navigableOverrides held {46:True} and no entry for 19.
                //
                // The per-frame watcher does not cover it either: it is edge-triggered against
                // _followRoadUsable/_followRoadOn, which both start false, and the opening state
                // off-road is false/false — so it matches the seed and returns without ever having
                // applied anything.
                RefreshFollowRoadButton();
                _bookmarkUsable = null;
            } else {
                _loader.Built += OnLoaderBuilt;
            }
        }

        private void OnLoaderBuilt(
            System.Collections.Generic.IReadOnlyList<BakAgain.UI.InputCore.NavWidget> widgets) {
            _loader.Built -= OnLoaderBuilt;
            AttachContent();
            RefreshCastButton();
            RefreshFollowRoadButton();
            _bookmarkUsable = null; // fresh entries: the next frame's watcher applies the gate to them
        }

        /// <summary>
        /// Greys out the cast button when nobody in the party can cast —
        /// <c>UI_UpdateCastingIcon</c>, which writes REQ_MAIN entry 6's enable gate from
        /// "does any active member have a non-zero AccuracyCasting MAXIMUM".
        ///
        /// <para>The maximum, not the current value, so a caster drained to nothing still gets the
        /// button — the same reading <see cref="GameData.Resources.Spells.SpellCasting.IsCaster"/>
        /// ports. Entry 6 is action 46, confirmed against REQ_MAIN rather than assumed.</para>
        ///
        /// <para>The original's gate blocks the mouse hit-test as well as keyboard navigation, so
        /// this leaves the button visible and turns both off.</para>
        /// </summary>
        private void RefreshCastButton() {
            if (_loader == null || !_loader.IsBuilt) {
                return;
            }
            bool caster = PartyHasACaster();
            _loader.SetEntryState(ActionCastSpell, visible: true, navigable: caster);
            // *** "Greys out" is a SPRITE SWAP, not a shade. *** menu_type_3_4 returns on the
            // enable gate and blits BICONS1#25, the bare stone, so a partyless-of-casters HUD shows
            // an empty disc where the sigil is. Turning navigation off alone left the sigil lit and
            // the button silently dead — this doc already claimed the greying that was missing.
            _loader.SetEntryGate(ActionCastSpell, !caster);
        }

        /// <summary>
        /// Turns road-following on or off.
        /// </summary>
        /// <remarks>
        /// <b>Engaging can refuse, and the button has to survive that.</b> The party must be on a
        /// road, facing along the lattice and not already travelling; when any of that fails
        /// <see cref="PartyMovement.TryEngageTravel"/> declines and the toggle simply stays off
        /// rather than lying about it.
        /// </remarks>
        private void ToggleFollowRoad() {
            if (_movement == null) {
                return;
            }

            if (_movement.IsTravelling) {
                _movement.DisengageTravel();
            } else {
                _movement.TryEngageTravel();
            }

            RefreshFollowRoadButton();
        }

        /// <summary>
        /// Greys the follow-road button out when there is no road to follow.
        /// </summary>
        /// <remarks>
        /// While travelling it stays live whatever the party is standing on, or the only way to
        /// stop would be to walk off the road first.
        /// </remarks>
        private void RefreshFollowRoadButton() {
            if (_loader == null || !_loader.IsBuilt) {
                return;
            }
            bool usable = _movement != null
                && (_movement.IsTravelling || _movement.StandsOnRoad());
            _loader.SetEntryState(ActionFollowRoad, visible: true, navigable: usable);
            // Measured against the original off-road on 2026-09-07: it shows the bare stone
            // (BICONS1#25) here and we showed the road wedge (#23, the toggle's OFF face), so
            // nothing on screen said whether road travel was available. See TASK-362.
            _loader.SetEntryGate(ActionFollowRoad, !usable);
        }

        private bool PartyHasACaster() {
            if (_gameSession?.IsActive != true) {
                return false;
            }
            foreach (byte characterId in _gameSession.ActivePartyIndices) {
                GameData.Resources.Character.ActorStat[] stats = _gameSession.StatsOf(characterId);
                if (stats == null) {
                    continue;
                }
                var casting = stats[(int)GameData.ActorAttribute.AccuracyCasting];
                if (casting != null
                    && GameData.Resources.Spells.SpellCasting.IsCaster(casting.Max)) {
                    return true;
                }
            }
            return false;
        }

        // Only for the pit handler's lazy PartyMovement accessor — see the handler list below.
        private VContainer.IObjectResolver _resolver;

        // A DI singleton, resolved once: Update asks for it several times a frame, and each container
        // lookup allocated ~0.5 KB (TASK-1033).
        private BakAgain.World.WorldRuntime _world;
        private BakAgain.World.WorldRuntime World =>
            _world ??= _resolver?.Resolve(typeof(BakAgain.World.WorldRuntime)) as BakAgain.World.WorldRuntime;

        private void AttachContent() {
            VisualElement root = _document?.rootVisualElement;
            if (root == null || _worldView != null) {
                return;
            }
            // World viewport RT as a child of hotspot_192 — or of the whole window under Enhanced
            // full-screen.
            _fullScreenShown = WantFullScreen();
            _fullScreen = new FullScreenViewport(_worldViewport,
                () => _fullScreenShown, () => new Vector2(Screen.width, Screen.height));
            _worldView = new WorldViewportView(_fullScreen, _logger);
            _worldView.SetWorldCamera(_pendingCamera);
            // Every new texture changes the camera's aspect, and the Enhanced lens follows it.
            _worldView.RenderTextureChanged += () => World?.RefreshTravelFov();
            _worldView.Attach(root);
            var interactionHandlers = new System.Collections.Generic.List<BakAgain.World.Interaction.IWorldInteractionHandler> {
                new BakAgain.World.Interaction.ContainerInteractionHandler(
                    _gameSession, _dialogManager, _inventoryMenu, _navigator, _puzzles, _clock,
                    (x, y) => World
                        ?.PlayChestExplosionAsync(x, y) ?? UniTask.CompletedTask,
                    () => _resolver?.Resolve(typeof(BakAgain.UI.Navigation.IScreenFade))
                        as BakAgain.UI.Navigation.IScreenFade),
                new BakAgain.World.Interaction.DoorInteractionHandler(
                    _gameSession, _dialogManager, _inventoryMenu, _navigator, _doorVisuals),
                new BakAgain.World.Interaction.BuildingInteractionHandler(
                    _gameSession, _dialogManager, _inventoryMenu, _navigator, _locations,
                    // Lazily, for the reason spelled out on the pit handler below: the fight lives
                    // on WorldRuntime, which is built at a different moment from this list.
                    (x, y) => World
                        ?.FireTrapEncounterAt(x, y) ?? BakAgain.World.Hotspots.HotspotService.TrapDispatch.Proceed),
                new BakAgain.World.Interaction.TraversalInteractionHandler(
                    _gameSession, _dialogManager, _inventoryMenu, _navigator),
                // Tunnels are NOT on the traversal handler — see TunnelClick. Lazily resolved for
                // the same reason the trap springers above are: the hotspot table lives on
                // WorldRuntime, which is built at a different moment from this list.
                new BakAgain.World.Interaction.TunnelInteractionHandler(
                    _gameSession, _dialogManager,
                    (x, y) => World
                        ?.FireZoneCrossingAt(x, y) ?? false),
                new BakAgain.World.Interaction.RiftMachineInteractionHandler(
                    _gameSession, _dialogManager),
                new BakAgain.World.Interaction.CatapultInteractionHandler(
                    _gameSession, _dialogManager),
                new BakAgain.World.Interaction.GraveInteractionHandler(
                    _gameSession, _dialogManager, _inventoryMenu, _navigator,
                    (x, y) => World
                        ?.FireTrapEncounterAt(x, y) ?? BakAgain.World.Hotspots.HotspotService.TrapDispatch.Proceed),
                // *** RESOLVED LAZILY, WHICH IS WHY THERE IS NO WIRING MOMENT. *** The pit crossing
                // is the only click that MOVES the party, and PartyMovement is built during the
                // world build while this list is assembled with the HUD. Pushing a seam in would
                // need a moment when both exist — world build is too early and the fight-start pass
                // that wires the corpse and combat seams is too late for a travel-time click.
                // WorldRuntime is a DI singleton whose constructor does not depend on this screen,
                // so asking for it on demand sidesteps the ordering entirely.
                new BakAgain.World.Interaction.PitInteractionHandler(
                    _gameSession, _dialogManager,
                    () => World?.Movement),
            };
            // Same document root WorldViewportView.Attach got — picking must map through the same
            // on-screen box the viewport itself was drawn into, so both resolve the stage from this
            // root (lazily, see CanonicalStage.FindOrCached) rather than being handed a snapshot
            // that may still be null at this point in the build order.
            _interaction = new WorldInteractionController(
                _pendingCamera, _fullScreen, _pointer, root, interactionHandlers,
                // A body on the arena is not a world object, so it comes back from the pick as
                // itself. The distance is measured here because this is what holds the camera.
                // *** THE CELL UNDER THE CURSOR NAMES THE TARGET, NOT THE SPRITE. *** The seam
                // hands back a roster identity because that is all the arena wants; see
                // HotspotService.CombatantAtPoint for why the pick is a grid lookup (TASK-589).
                pickCombatant: (slot, party, isPrimary) =>
                    _hotspotTarget?.Invoke(slot, party, isPrimary),
                pickGround: p => _hotspotGround?.Invoke(p),
                combatantAtPoint: p => _combatantAtPoint?.Invoke(p),
                hoverPointOverride: () => TouchInputState.Instance?.CombatHoverScreenPoint,
                // Resolved on demand for the reason the trap springers above are (TASK-795).
                hintEncounter: (member, isPrimary) => World
                    ?.HintEncounter(member.EncounterNumber, member.CreatureNumber, isPrimary),
                // The corpse reach shrinks underground (handle_Corpse @0x76a0a).
                underground: () => World?.Underground ?? false,
                anchorDialog: p => _dialogManager?.SetWorldAnchor(p),
                lootCorpse: (corpse, isPrimary) => {
                    if (corpse == null || _pendingCamera == null) {
                        return;
                    }
                    long fine = (long)(UnityEngine.Vector3.Distance(
                        _pendingCamera.transform.position, corpse.transform.position)
                        * BakAgain.World.Converters.BakCoordinateConverter.WorldScale);
                    // Resolved on demand: a body can be clicked before this session's first fight -- one
                    // a save was loaded beside, or one a dialog left (TASK-1170).
                    World
                        ?.LootCorpse(corpse.RosterSlot, corpse.EncounterNumber, fine, isPrimary);
                });

            // Compass into the FRAME.SCR compass window. That window is a fixed design rect with no
            // native REQ element, so the extractor synthesizes one (UserInterface.CompassWindowActionId)
            // at the RE-verified drawCompass rect — read it here like any REQ element. Parent to the
            // centered canonical stage (not the raw root) so the canonical rect lands correctly at any aspect.
            if (_loader.TryGetElementRect(
                    GameData.Resources.Menu.UserInterface.CompassWindowActionId, out Rect compassRect)) {
                _compass = new CompassView(_gameSession, _resources);
                _compass.BuildAsync(CanonicalStage.GetOrCreate(root, _loader.Frame), compassRect, this).Forget();
            } else {
                _logger.LogWarning("InGameScreen: compass window REQ element missing; compass skipped.");
            }

            if (_loader.TryGetElementRect(ActionWorldViewport, out Rect viewportRect)) {
                VisualElement combatStage = CanonicalStage.GetOrCreate(root, _loader.Frame);
                _combatFrame = BuildCombatFrame(combatStage, viewportRect.yMax);
                AttachCombatGuard(combatStage, viewportRect.yMax);
            }
            // The compass's arrow buttons are REQ_MAIN widgets, so they sit above the combat frame;
            // the arena's REQ has none, so a fight hides them with the rest of the compass.
            var arrows = new System.Collections.Generic.List<VisualElement>();
            foreach (int id in new[] { ActionMoveForward, ActionMoveBackward, ActionTurnLeft, ActionTurnRight }) {
                VisualElement arrow = root.Q($"imagebutton_{id}");
                if (arrow != null) {
                    arrows.Add(arrow);
                }
            }
            _compassArrows = arrows.ToArray();
            _combatChromeShown = false; // a rebuilt HUD starts as travel; Update re-applies a fight

            // The active-spell effects strip, at the top of the frame. Its position is the
            // original's own and not a REQ element, so it comes from the layout model rather than
            // from a rect looked up here.
            _effectCaption = new SpellEffectCaptionView(_gameSession, _resources, _logger);
            _effectCaption.BuildAsync(CanonicalStage.GetOrCreate(root, _loader.Frame), this).Forget();

            // The arena's parchment readout -- the shoot menu's target panel and the melee attack
            // preview both draw on it. Built here rather than on a REQ panel because it sits at
            // screen coordinates REQ knows nothing about, and because the two menus that share the
            // strip must not each own a copy -- see HudParchmentPanelView.
            _combatPanel = new BakAgain.UI.Combat.HudParchmentPanelView(_resources, _logger);
            _combatPanel.BuildAsync(CanonicalStage.GetOrCreate(root, _loader.Frame), this).Forget();

            // The Android touch aids, in the side bars only (spec 2026-09-29-android-touch-aids-design.md).
            if (BakAgain.UI.InputCore.TouchInputState.Instance != null) {
                _touchControls = new TouchControlsView(BakAgain.UI.InputCore.TouchInputState.Instance, _pointer,
                    new GameData.Resources.Layout.TouchControlsLayout());
                _touchControls.Build(root, CanonicalStage.GetOrCreate(root, _loader.Frame));
                // Combat: the cursor feeds the hover pick; attacks take the mouse click's path.
                _touchTargeting = new CombatTouchTargeting(TouchInputState.Instance,
                    p => _interaction?.CombatantAtScreenPoint(p),
                    (slot, party, primary) => _hotspotTarget?.Invoke(slot, party, primary));
                _touchControls.PadBandTopOverride = () => _fullScreen != null && _fullScreen.Active && !AFightIsRunning()
                    ? _enhancedLayout.TouchPadBandTop : (float?)null;
                _touchControls.MoveRequested += GroundClickAtCursor;
                _touchControls.MeleeRequested += thrust => _touchTargeting?.Melee(thrust);
            }

            // Party heads into portrait hotspots (existing view).
            _partyHeads = new PartyHeadsView(_gameSession, _resources);
            _partyHeads.Attach(root);
            _partyHeads.RenderAsync().Forget();
            var town = new PartyTownName(_gameSession, _resources, this);
            _hud = new EnhancedHudLayout(root, _gameSession, _clock, _enhancedLayout.StatusFontFraction,
                EnhancedHudLayout.Travel, () => town.Current);
            _hud.WaitingChanged += on => {
                if (_resolver?.Resolve(typeof(BakAgain.Core.Services.PartyUpkeepService)) is BakAgain.Core.Services.PartyUpkeepService u) u.RestPromptMuted = on;
            };
            _combatHud = new BakAgain.UI.Combat.Enhanced.EnhancedCombatHudHost(root, _combatLayout,
                () => PhoneHudOverride ?? Application.isMobilePlatform, id => _combatStoneImage?.Invoke(id));
            _combatHud.Built += hud => {
                hud.ResetViewPressed += () => _resetArenaView?.Invoke();
            };
        }

        /// <summary>
        /// Runs a committed cast.
        /// </summary>
        /// <remarks>
        /// A cancelled choice reports a negative power and is simply dropped — the original's
        /// dispatcher matches nothing for it, the same as for a spell it does not recognise.
        /// </remarks>
        private void OnSpellCommitted(int spellNumber, int power, int duration) {
            if (power <= 0 || _fieldSpells == null || _castScreen == null) {
                return;
            }
            // *** A CAST IN A FIGHT IS NOT A FIELD CAST. *** HotspotService owns that one and arms
            // target selection with it; running the field dispatcher too would resolve the same
            // commit twice — and for the nine field spells it would actually do something.
            if (_inCombat?.Invoke() == true) {
                return;
            }
            // The screen stays up behind the spell's text and pops when it is done (TASK-1128 row 1).
            _castScreen.HoldUntil(_fieldSpells.CastAsync(_castScreen.CasterId, spellNumber, power, duration));
        }

        /// <summary>
        /// Keeps the follow-road button in step with the movement, which changes without input.
        /// </summary>
        /// <remarks>
        /// Gated on the state actually changing: SetEntryState re-raises Built, so refreshing every
        /// frame would rebuild the REQ every frame.
        /// </remarks>
        private void RefreshFollowRoadState() {
            if (_movement == null) {
                return;
            }
            bool usable = _movement.IsTravelling || _movement.StandsOnRoad();
            if (usable == _followRoadUsable && _movement.IsTravelling == _followRoadOn) {
                return;
            }
            _followRoadUsable = usable;
            _followRoadOn = _movement.IsTravelling;
            RefreshFollowRoadButton();
        }

        private bool _followRoadUsable;
        private bool _followRoadOn;

        /// <summary>
        /// Greys the bookmark out while the game has no save directory, as the original does on every redraw of the
        /// travel screen (MainGameLoop @0x6c1da: REQ_MAIN entry 7, action 0x30, gated on !selectedDirectory). The port's
        /// "has a directory" is <see cref="GameSession.HasSaveLocation"/> (TASK-855), set by the first save or a
        /// restore. Edge-triggered from a null seed, so the opening state is always applied (TASK-1177 row 3).
        /// </summary>
        private void RefreshBookmarkState() {
            if (_loader == null || !_loader.IsBuilt) {
                return;
            }
            bool usable = _gameSession != null && _gameSession.HasSaveLocation;
            if (usable == _bookmarkUsable) {
                return;
            }
            _bookmarkUsable = usable;
            _loader.SetEntryState(ActionBookmark, visible: true, navigable: usable);
            _loader.SetEntryGate(ActionBookmark, !usable);
        }

        private bool? _bookmarkUsable;

        /// <summary>
        /// Holds the encamp button in its highlighted frame for as long as the camp panel is up.
        /// </summary>
        /// <remarks>
        /// The camp panel is the only travel-HUD screen that leaves this button strip showing —
        /// the cast screen replaces the strip with its own entries, and map/bookmark/options open
        /// no screen at all — so this is the whole of the rule on this screen rather than a first
        /// case of several. See <see cref="UserInterfaceLoader.SetEntryHeld"/> for the measurement.
        ///
        /// <para>Reconciled per frame like <see cref="RefreshFollowRoadState"/> rather than pushed
        /// from <see cref="PrimaryAction"/>: the panel closes from its own Exit button, so nothing
        /// on this side sees the release.</para>
        /// </remarks>
        private void RefreshEncampButtonFace() {
            bool held = _campMenu != null && _campMenu.IsOpen;
            if (held == _encampHeld) {
                return;
            }
            _encampHeld = held;
            _loader?.SetEntryHeld(ActionEncamp, held);
        }

        private bool _encampHeld;

        private void TeardownContent() {
            if (_loader != null) {
                _loader.Built -= OnLoaderBuilt;
            }
            _worldView?.Dispose(); _worldView = null;
            _partyHeads?.Dispose(); _partyHeads = null;
            _effectCaption?.Dispose(); _effectCaption = null;
            _combatPanel?.Dispose(); _combatPanel = null;
            if (_combatController != null && _combatHud != null) {
                _combatController.Changed -= _combatHud.Invalidate;
            }
            _combatController = null;   // the world drops and rebuilds it with the HUD (Minor 5)
            _combatHud?.Release();
            _combatHud = null;
            _touchControls?.Dispose(); _touchControls = null;
            _touchTargeting = null;
            _compass = null;
            _combatFrame = null;
            _combatGuard = null;
            _compassArrows = System.Array.Empty<VisualElement>();
            _interaction = null;
            _hud?.Revert(); _hud = null;
            if (_loader != null) _loader.DimGatedFaces = false;
            RestoreLookCursor();
        }

        private async UniTask FadeRootAsync(VisualElement root, float from, float to) {
            if (_fadeSeconds <= 0f || from == to) { root.style.opacity = to; return; }
            root.style.opacity = from;
            float elapsed = 0f;
            while (elapsed < _fadeSeconds) {
                elapsed += Time.unscaledDeltaTime;
                root.style.opacity = Mathf.Lerp(from, to, Mathf.Clamp01(elapsed / _fadeSeconds));
                await UniTask.Yield(PlayerLoopTiming.Update);
            }
            root.style.opacity = to;
        }

        // Teardown safety net: dispose all sub-views even if this GameObject is
        // deactivated/destroyed by a path other than Hide(). Idempotent: when Hide() drove
        // the deactivation it already disposed and nulled, so this is a no-op then.
        private void OnDisable() => TeardownContent();

        // Per-frame: refresh the compass + world view, and drive movement — but only while the
        // travel surface owns input. The gate (TravelLayerHost.IsInputActive) is false whenever a
        // menu/modal is resolved above travel, so a dialog/help/confirm over the HUD structurally
        // stops movement (the old poller ran unconditionally). Movement itself lives in the
        // ClassicMovementDriver.
        /// <summary>
        /// The bookmark quick-save — <c>saveMenu_writeBookmark</c>, reached from the world loop's
        /// action 0x30. The rules (slot, header name, dialogs) are <see cref="BookmarkSave"/>.
        /// </summary>
        private async void SaveBookmark() {
            // The verify prompt is resource.cfg's "bookmarkverify", on unless set to 0 (LoadConfig @0x43a40).
            await SaveBookmarkFlow(_dialogManager, _gameSession != null && _gameSession.HasSaveLocation,
                BakAgain.ResourceManagement.BakResourceSettings.ResourceConfig.BookmarkVerify,
                async () => {
                    bool ok = await _saveGameService.SaveAsync(
                        _gameSession.CurrentSaveDirectory, BookmarkSave.Slot, BookmarkSave.HeaderName);
                    if (!ok) {
                        _logger.LogError("Bookmark write failed for {Dir}.", _gameSession.CurrentSaveDirectory);
                    } else {
                        SaveLoadMenuBase.ForgetLastGame();
                    }
                    return ok;
                });
        }

        /// <summary>
        /// The original's saveMenu_writeBookmark @0x6fbad in order: no directory -> 0x8f; the verify prompt (on by default),
        /// declined -> 0x14d; accepted -> 0x14e stays drawn while the file is written; then SILENCE on
        /// success and 0x90 only on failure (TASK-752 — this was inverted, so every good bookmark said
        /// it could not be saved).
        /// </summary>
        internal static async UniTask SaveBookmarkFlow(BakAgain.UI.IDialogManager dialogs, bool hasSaveDirectory,
            bool verify, System.Func<UniTask<bool>> write) {
            if (!BookmarkSave.CanSave(hasSaveDirectory)) {
                await dialogs.ShowById(BookmarkSave.NoSlotDialog);
                return;
            }
            if (verify) {
                if (!await dialogs.ShowAcceptOrCancelById(BookmarkSave.VerifyPromptDialog)) {
                    // Drawn without a wait and left on screen until the world next repaints, which
                    // without input is never: measured on c740, still up seconds later. Shown here
                    // as a page the next input dismisses (that input is not also passed to the world).
                    await dialogs.ShowById(BookmarkSave.VerifyDeclinedDialog);
                    return;
                }
                await DisplayById(dialogs, BookmarkSave.VerifyAcceptedDialog);
            }
            bool ok = await write();
            dialogs.ClearDialog();
            if (!ok) {
                await dialogs.ShowById(BookmarkSave.WriteFailedDialog);
            }
        }

        private static async UniTask DisplayById(BakAgain.UI.IDialogManager dialogs, int id) {
            GameData.Resources.Dialog.DialogPlay play = await dialogs.ResolveById(id);
            if (play != null) {
                await dialogs.DisplayEntry(play);
            }
        }


        /// <summary>
        /// RShift+Alt+` with RESOURCE.CFG's knockknock switch set opens CHEAT CENTRAL (MainGameLoop @0x6c1da).
        /// </summary>
        private void OpenCheatCentralOnItsChord() {
            var keys = _resolver?.Resolve<BakAgain.UI.InputCore.ICheatInput>();
            if (keys == null || !keys.CheatKeyPressed || !keys.CheatChordHeld
                || !BakAgain.ResourceManagement.BakResourceSettings.ResourceConfig.KnockKnock) {
                return;
            }
            _navigator?.Push(_resolver.Resolve<BakAgain.UI.Cheats.KnockKnockCheatScreen>()).Forget();
        }

        private void Update() {
            if (!_visible) {
                return;
            }
            if (_pointer != null && _pointer.Primary.PressedThisFrame && Time.frameCount > _revealFrame) {
                _pressFromAbove = false;   // a new press is this screen's own
            }
            _compass?.Refresh();
            ReopenTheMapAfterAFight();
            _touchControls?.Refresh(AFightIsRunning(), AFightIsRunning() && EnhancedCombatActive);
            HandleTouchLongPress();
            ClearTouchTargetingAfterAFight();
            HandleTouchCursor();
            // The hour's "yawned" text comes before the light and the captions change (TASK-1112 row 9).
            bool announcing = _afflictionUpkeep?.AnnouncementsHoldTheWorld ?? false;
            if (!announcing) {
                _effectCaption?.Refresh();
            }
            RefreshCombatChrome();
            RefreshShootPanel();
            TurnActingCombatantToCursor();
            // Every frame rather than on a dirty flag: the original raises lightNeedsUpdate whenever
            // a source moves AND recomputes on the clock, and a source that flickers (dragon's
            // breath) changes without anything setting a flag. Recomputing is a handful of integer
            // operations and three global shader writes.
            if (!announcing) {
                _lighting?.Refresh();
            }
            RefreshFollowRoadState();
            RefreshBookmarkState();
            RefreshEncampButtonFace();
            // A fight starting or ending, or the option changing on Preferences OK.
            if (_worldView != null && WantFullScreen() != _fullScreenShown) {
                _fullScreenShown = !_fullScreenShown;
                _worldView.Rehost();
            }
            SyncEnhancedHud();
            _worldView?.Tick();
            // Not in a fight: the arena runs instead of the world loop in the original, and the touch
            // aids' C3 pad (which sets the same held-pad state) moves the combat cursor there.
            bool travelling = _travelHost != null && _travelHost.IsInputActive && !ArenaOnScreen();
            if (travelling && _gameSession != null && _gameSession.CameraLiftRequested && !_lifting) {
                _gameSession.CameraLiftRequested = false;
                LiftCameraAsync().Forget();
            }
            // While lifted the arrows look around instead of walking (the original's loop owns them).
            // A world click's handler (a chest's explosion, a door's swing) holds the party, as the
            // original's single-threaded click does (TASK-1104).
            bool clickRunning = _interaction?.Busy ?? false;
            _movementDriver?.Tick(PartyMayMove(travelling, _lifting, clickRunning, _gameSession?.DialogsPlaying ?? 0,
                _locations?.IsOpen ?? false));
            TickMouseLook(travelling && !_lifting);
            TickSwing();
            if (travelling) {
                OpenCheatCentralOnItsChord();
            }
            // The world's ambient SFX, ticked where the original ticks it — from the world loop,
            // which a dialog, a screen or a fight blocks (MainGameLoop @0x6c1da), so only while travelling
            // (TASK-1112). The driver converts frames to game ticks itself, so this passing
            // Time.deltaTime does NOT tie the sound rate to the frame rate.
            if (travelling) {
                BakAgain.Audio.AmbientSoundDriver.Instance?.Tick(Time.deltaTime);
            }
            // Flow's own per-iteration work — currently the chapter transition a dialog asked for.
            // Runs while the travel screen is VISIBLE, which it still is under a dialog: the pump
            // itself waits for GameSession.DialogsPlaying to reach 0.
            _worldLoopPump?.Invoke();
            // The world loop's other per-iteration job: a pit recorded by the previous step drops
            // the party now, a frame after the step onto it rendered.
            _movement?.TickPendingDescent();
            EndTheLoopIfThePartyIsDown();
            TellQueuedAfflictions();
        }

        /// <summary>
        /// Keeps the shoot menu's parchment showing whatever the cursor is over.
        /// </summary>
        /// <remarks>
        /// <b>The pick only runs while the fight has asked for the panel.</b> The seam is null
        /// outside a fight and answers null whenever the shoot menu is down, so travel costs one
        /// null test per frame and nothing else — but the null answer still has to reach the view,
        /// or the panel would stay on screen after the menu it belongs to closed.
        ///
        /// <para><b>Per frame rather than on a cursor-move event</b>, because that is the question
        /// being asked: the original redraws on <c>hudState = 2</c>, raised when the cursor lands on
        /// a different tile, and a tile change is not a pointer event — the party's camera can move
        /// the arena under a stationary cursor. The view compares what it is about to draw against
        /// what it drew and skips the rebuild when they match.</para>
        /// </remarks>
        /// <summary>
        /// Turns the acting combatant to face the cursor — <c>combat_actor_face_cursor</c> @0x5EBBB.
        /// </summary>
        /// <remarks>
        /// <b>Per frame, like the shoot panel above, and for the same reason.</b> The original
        /// redraws on a TILE change rather than a pointer event, because the party's camera can move
        /// the arena under a stationary cursor. Asking every frame and letting the seam answer null
        /// when the facing is unchanged reproduces that without a pointer-move subscription.
        ///
        /// <para>Cheap when idle: one raycast, and the seam is null outside a fight.</para>
        /// </remarks>
        private void TurnActingCombatantToCursor() {
            if (_combatFace == null || _interaction == null || !(_inCombat?.Invoke() ?? false)) {
                return;
            }
            UnityEngine.Vector3? floor = _interaction.HoverGroundPoint();
            if (floor.HasValue) {
                _combatFace(floor.Value);
            }
        }

        // Turns the acting combatant toward a floor point. Set with the other combat seams; null
        // outside a fight, which is what gates the work above.
        private System.Action<UnityEngine.Vector3> _combatFace;

        internal void SetCombatFaceSeam(System.Action<UnityEngine.Vector3> face) =>
            _combatFace = face;

        /// <summary>
        /// The arena's own frame, laid over the travel frame's lower band.
        /// </summary>
        /// <remarks>
        /// <b>The original swaps the whole screen for a fight</b>: <c>combat_arena_round_trans_show</c>
        /// loads <c>cframe.scx</c> (<c>combat_arena_round_trans_show</c> @0x605ec), which has no compass diamond, one portrait
        /// socket and a parchment where FRAME.SCR has three portrait holes. Above the viewport's
        /// bottom edge the two frames are the same art, and FRAME.SCR's viewport area is opaque (see
        /// <c>CastScreen.DrawChromeAsync</c>), so only the band below it is laid over -- behind the REQ
        /// widgets and the combat panels, which draw their own parchment and portrait on top.
        /// </remarks>
        private VisualElement BuildCombatFrame(VisualElement stage, float splitY) {
            var band = new VisualElement {
                name = "combat_frame",
                pickingMode = PickingMode.Ignore,
                style = {
                    position = Position.Absolute,
                    left = 0,
                    top = splitY,
                    width = BakAgain.Graphics.Canonical.Width,
                    height = BakAgain.Graphics.Canonical.Height - splitY,
                    overflow = Overflow.Hidden,
                    display = DisplayStyle.None,
                },
            };
            var image = new VisualElement {
                pickingMode = PickingMode.Ignore,
                style = {
                    position = Position.Absolute,
                    left = 0,
                    top = -splitY,
                    width = BakAgain.Graphics.Canonical.Width,
                    height = BakAgain.Graphics.Canonical.Height,
                    // The SCX is 320x200 source pixels; the stage is canonical 1600x1200.
                    backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100)),
                },
            };
            band.Add(image);
            stage.Insert(0, band);
            LoadCombatFrameAsync(image).Forget();
            return band;
        }

        private async UniTaskVoid LoadCombatFrameAsync(VisualElement image) {
            Sprite frame = await _resources.LoadAssetAsync<Sprite>(CombatFrameAddress, this);
            if (frame == null) {
                _logger.LogWarning("InGameScreen: {Frame} did not load; a fight keeps the travel frame.",
                    CombatFrameAddress);
                return;
            }
            image.style.backgroundImage = Background.FromSprite(frame);
        }

        /// <summary>
        /// A fight does not run REQ_MAIN, so none of its entries answer while one is up.
        /// </summary>
        /// <remarks>
        /// <b>The travel HUD stays on screen during a fight and its hotspots stayed LIVE under the
        /// combat strip.</b> The band <see cref="BuildCombatFrame"/> paints over them is
        /// <c>PickingMode.Ignore</c>, so a click on what looks like the combat stats readout went
        /// straight through to the party-portrait hotspot beneath and opened that member's pack.
        /// Reported 2026-09-20 (TASK-590), and it was true of every other entry too — map, cast,
        /// encamp, options, bookmark, and the right-click help and character sheet on top of them.
        ///
        /// <para>The original cannot have this bug because it never runs the page. The original's combat_arena_mode_enter @0x5f2c0
        /// loads combat.dat and shoot.dat and the fight loop polls those —
        /// <c>menu_pollInput(pMenuData_combat_dat)</c>, <c>pMenuData_shoot_dat</c> — while
        /// REQ_MAIN's page, which owns portrait actions 2/3/4, is simply not polled. The faithful
        /// port of "not polled" is "answers nothing".</para>
        ///
        /// <para><b>Here rather than on the elements' <c>pickingMode</c>, for two reasons.</b> The
        /// per-frame refreshers (<see cref="RefreshCastButton"/>,
        /// <see cref="RefreshFollowRoadButton"/>) rewrite that field from their own rules and would
        /// hand entries back mid-fight; and picking governs the MOUSE only, while the REQ
        /// accelerators reach these same actions from the keyboard.</para>
        ///
        /// <para>Reads the predicate rather than <see cref="_combatChromeShown"/>, which is a
        /// paint flag: a rebuilt HUD resets it to false and waits for the next frame to re-apply a
        /// fight, and a click in that window is exactly what this refuses.</para>
        ///
        /// <para>The world viewport is the one entry that stays live — the arena is clicked
        /// through it.</para>
        /// </remarks>
        internal bool RefusedDuringAFight(int actionId) =>
            (_inCombat?.Invoke() ?? false) && actionId != ActionWorldViewport;

        // Every frame, so only a change does anything (TASK-576 was this call without the guard).
        // The Enhanced HUD is up while the world is full-window, and out of sight while anything is
        // open over the travel screen: a dialog over travel cuts a hole at the world viewport, and the
        // HUD (and the spell plaque, which no frame art surrounds any more) would show through it.
        private void SyncEnhancedHud() {
            if (_hud == null) {
                return;
            }
            bool wasApplied = _hud.Applied;
            bool shown = _travelHost != null && _travelHost.IsInputActive;
            SyncCombatHud();
            _hud.Sync(_fullScreen != null && _fullScreen.Active, shown && !EnhancedCombatActive);
            if (_loader != null) _loader.DimGatedFaces = _hud.Applied;   // TASK-1257
            _effectCaption?.SetVisible(!_hud.Applied || _hud.Shown, onlyWithRunes: _hud.Applied);
            if (wasApplied && !_hud.Applied) {
                // The revert un-hides the compass arrows; a fight that has just started hid them a
                // moment ago in this same frame, so have the chrome re-applied.
                _combatChromeShown = !(_inCombat?.Invoke() ?? false);
                RefreshCombatChrome();
            }
        }

        // Enhanced combat (TASK-972): the chosen HUD in place of the Classic combat menu, latched per turn.
        internal void SyncCombatHudForTest() => SyncCombatHud();

        private void SyncCombatHud() {
            if (_combatHud == null) {
                return;
            }
            bool phone = PhoneHudOverride ?? Application.isMobilePlatform;
            int lines = phone ? PhonePeekLogLines : DesktopLedgerLogLines;
            // Not the travel layer's state: in a fight the combat menu's layer is on top of it. A screen
            // pushed over the fight deactivates this one, so only a dialog page has to be checked.
            // *** LEFT, BUT THE ARENA IS STILL UP. *** The outcome line is shown over it, and the
            // original keeps its combat panel drawn under the line (runCombatEncounter @0x62aaa): the HUD holds
            // its last picture and the Classic menu stays hidden until the arena goes (TASK-1125 #7).
            bool fighting = AFightIsRunning();
            bool outcome = !fighting && ArenaOnScreen();
            _combatHud.Sync(GameOptions.IsOn(EnhancedFeature.Combat), fighting || outcome, _combatTurn?.Invoke(),
                () => _combatController?.Model(lines) ?? _combatHudModel?.Invoke(lines), _classicCombatMenu?.Invoke(),
                // Not before the fight is under way: the entry line and the opening enemy turns show no
                // combat HUD in the Classic game either.
                outcome ? _combatHud.Hud?.Shown ?? false : !DialogManager.PageOverTheWorld && FightUnderWay(),
                hold: outcome || (_arenaBusy?.Invoke() ?? false));
            // The controller owns the forecast in the model; the world hands back the one for this
            // fight's service (the same instance until the zone's service changes).
            var controller = _combatHud.Hud != null ? _combatControllerFor?.Invoke(_combatHud.Hud, phone) : null;
            if (controller != _combatController && controller != null) {
                if (_combatController != null) {
                    _combatController.Changed -= _combatHud.Invalidate;
                }
                controller.Changed += _combatHud.Invalidate;
            }
            _combatController = controller ?? _combatController;
            SyncEnhancedCombatNav();
            TickEnhancedCombatPointer();
        }

        // Tab and the arrows walk the combat menu's widgets, which are the Classic buttons wherever the
        // Classic layout put them: with the Enhanced band up the cursor landed on a foe card or on empty
        // band (owner, 2026-11-01). While the desktop band shows, the same layer walks its stones instead;
        // the Classic list goes back when a Classic turn (or no fight) takes over.
        private void SyncEnhancedCombatNav() {
            BakAgain.UI.InputCore.MenuLayerHost host = _classicCombatNav?.Invoke();
            bool enhanced = EnhancedCombatActive && _combatHud.Hud is BakAgain.UI.Combat.Enhanced.DesktopCombatHud;
            if (!enhanced || host != _enhancedNavHost || host?.Layer != _enhancedNavLayer) {
                if (_enhancedNavLayer is BakAgain.UI.InputCore.NavigableLayer taken) {
                    taken.ArrowsTaken = false;
                }
                if (_enhancedNavHost != null) {
                    var loader = _enhancedNavHost.GetComponent<BakAgain.ResourceManagement.Loaders.UserInterfaceLoader>();
                    if (loader != null && loader.CurrentNavWidgets != null) {
                        _enhancedNavHost.SetWidgets(loader.CurrentNavWidgets);
                    }
                }
                _enhancedNavHost = null;
                _enhancedNavLayer = null;
            }
            if (!enhanced || host == null || _enhancedNavHost == host || !host.HasNavigableLayer) {
                return;
            }
            var desk = (BakAgain.UI.Combat.Enhanced.DesktopCombatHud)_combatHud.Hud;
            var widgets = new System.Collections.Generic.List<BakAgain.UI.InputCore.NavWidget>();
            foreach ((VisualElement stone, System.Action press) in desk.NavStones()) {
                widgets.Add(new BakAgain.UI.InputCore.NavWidget(stone, stone.name, () => CanonicalRectOf(stone), press, null));
            }
            if (host.SetWidgets(widgets)) {
                _enhancedNavHost = host;
                _enhancedNavLayer = host.Layer;
                // The arrows pan the camera (owner, 2026-11-01); Tab walks the stones.
                ((BakAgain.UI.InputCore.NavigableLayer)host.Layer).ArrowsTaken = true;
            }
        }

        // A panel element's rect in the canonical space the software cursor is warped in (this screen's stage).
        private Rect CanonicalRectOf(VisualElement element) {
            VisualElement stage = BakAgain.UI.CanonicalStage.Find(_document?.rootVisualElement);
            Rect wb = element.worldBound;
            if (stage == null || float.IsNaN(wb.x) || wb.width <= 0f) {
                return Rect.zero;
            }
            Vector2 min = stage.WorldToLocal(wb.min), max = stage.WorldToLocal(wb.max);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>
        /// Enhanced combat's board pointer (TASK-972): the mouse's hover feeds the controller's
        /// forecast when it moves to another cell or combatant; a still finger is the long press.
        /// </summary>
        private void TickEnhancedCombatPointer() {
            if (_combatController == null || _pointer == null || !EnhancedCombatActive) {
                _enhancedHold?.Reset();
                return;
            }
            if (_pointer.IsPresent) {
                var hover = _pointer.CanPoint && StartsOnWorld(_pointer.ScreenPosition) && !(_combatCamera?.Dragging ?? false)
                    ? BoardAt(_pointer.ScreenPosition) : default;
                if (hover != _boardHover) {
                    _boardHover = hover;
                    PointController(hover);
                }
                return;
            }
            // The finger as UI Toolkit's own events report it, as the travel long press reads it: the
            // polled pointer never saw a held finger on the owner's phone (2026-09-30).
            if (_touchControls == null) {
                return;
            }
            _enhancedHold ??= new EnhancedTouchHold(_combatLayout.LongPressSeconds, _enhancedLayout.DragThresholdPx);
            Vector2 at = PanelToScreen(_touchControls.TouchPosition);
            if (_enhancedHold.Tick(_touchControls.PressSerial, _touchControls.TouchDown && !(_combatCamera?.Dragging ?? false),
                    at, Time.realtimeSinceStartup) && StartsOnWorld(at)) {
                PointController(BoardAt(at));
                _combatController.LongPress();
            }
        }

        // Panel coordinates (top-left origin, panel units) to Input System screen coordinates.
        private Vector2 PanelToScreen(Vector2 panel) {
            VisualElement tree = _document?.rootVisualElement?.panel?.visualTree;
            float sx = tree != null && tree.layout.width > 0f ? Screen.width / tree.layout.width : 1f;
            float sy = tree != null && tree.layout.height > 0f ? Screen.height / tree.layout.height : 1f;
            return new Vector2(panel.x * sx, Screen.height - panel.y * sy);
        }

        private ((int Column, int Row)? Cell, (int RosterSlot, bool PartyMember)? Who) BoardAt(Vector2 screen) {
            Vector3? floor = _interaction?.GroundPointAtScreenPoint(screen);
            return (floor.HasValue ? _cellAtPoint?.Invoke(floor.Value) : null, _interaction?.CombatantAtScreenPoint(screen));
        }

        private void PointController(((int Column, int Row)? Cell, (int RosterSlot, bool PartyMember)? Who) at) =>
            _combatController.Point(at.Cell?.Column, at.Cell?.Row, at.Who?.RosterSlot, at.Who?.PartyMember ?? false);

        /// <summary>
        /// A click or tap on the world in an Enhanced fight goes to the controller; true when it did.
        /// A Classic turn, or a Classic pick still armed (a spell's or a shot's target), keeps the
        /// Classic path.
        /// </summary>
        internal bool EnhancedCombatClick(bool isPrimary, Vector2 screen, bool middle = false) {
            if (_combatController == null || !EnhancedCombatActive || (_combatPickPending?.Invoke() ?? false)) {
                return false;
            }
            if (_enhancedHold != null && _enhancedHold.TakeTap(_touchControls?.PressSerial ?? -1)) {
                return true;   // the release of a long press is not also a tap
            }
            PointController(BoardAt(screen));
            if (middle) {
                _combatController.Middle();
            } else if (isPrimary) {
                _combatController.Primary(BakAgain.UI.InputCore.InputDriver.ShiftHeld);
            } else {
                _combatController.Secondary();
            }
            return true;
        }

        private System.Func<bool> _combatPickPending;

        internal void SetCombatPickPendingSeam(System.Func<bool> pending) => _combatPickPending = pending;

        // The idle ledger's log (desktop) and the phone's idle peek, in lines.
        private const int DesktopLedgerLogLines = 6;
        private const int PhonePeekLogLines = 3;

        /// <summary>
        /// Lays a transparent, click-taking band over the travel HUD below the world viewport, shown
        /// only in a fight (TASK-957).
        /// </summary>
        /// <remarks>
        /// <see cref="RefusedDuringAFight"/> drops the travel actions, but the travel widgets were still
        /// PICKED: the combat REQ covers only its own stones, which are smaller than the travel ones, and
        /// the capability stone is blank and unpickable whenever an enemy is adjacent (COMBAT.DAT ships
        /// entry 14 Disabled). So a click there reached the follow-road toggle, lit its hover face and
        /// played its press sound; the portraits and the edges of map, bookmark and options were
        /// reachable the same way. The original never polls REQ_MAIN in a fight (combat_arena_mode_enter @0x5f2c0)
        /// and a click on a gated entry hits nothing (menu_resolveHoverAndClick @0x2c97f), so it makes no sound at all.
        /// The band is the area <see cref="BuildCombatFrame"/> paints the arena's frame over; the combat
        /// HUD's own stones (tier -1) sit above this document and keep their clicks, and the viewport
        /// above the band keeps the arena's.
        /// </remarks>
        internal void AttachCombatGuard(VisualElement stage, float splitY) {
            _combatGuard = new VisualElement {
                name = "combat_click_guard",
                pickingMode = PickingMode.Position,
                style = {
                    position = Position.Absolute,
                    left = 0,
                    top = splitY,
                    width = BakAgain.Graphics.Canonical.Width,
                    height = BakAgain.Graphics.Canonical.Height - splitY,
                    display = DisplayStyle.None,
                },
            };
            stage.Add(_combatGuard);
        }

        private VisualElement _combatGuard;

        internal void RefreshCombatChrome() {
            bool inCombat = (_inCombat?.Invoke() ?? false) || (_arenaShown?.Invoke() ?? false);
            // Enhanced combat (TASK-972): the band replaces the original's frame, and the arena is
            // full-window, so the frame and its click guard stay down.
            bool chrome = inCombat && !EnhancedArenaOnScreen();
            if (chrome == _combatChromeShown) {
                return;
            }
            _combatChromeShown = chrome;
            if (_combatFrame != null) {
                _combatFrame.style.display = chrome ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_combatGuard != null) {
                _combatGuard.style.display = chrome ? DisplayStyle.Flex : DisplayStyle.None;
                // In front of every travel widget, whatever was added to the stage after it.
                _combatGuard.BringToFront();
            }
            foreach (VisualElement arrow in _compassArrows) {
                arrow.style.display = inCombat ? DisplayStyle.None : DisplayStyle.Flex;
            }
            _compass?.SetVisible(!inCombat);
        }

        private void RefreshShootPanel() {
            if (_combatPanel == null || HoldsTheStatsPanel) {
                return;
            }
            if (_combatPanelContent == null) {
                _combatPanel.Show(null);
                return;
            }
            (int RosterSlot, bool PartyMember)? hovered = _interaction?.HoverCombatant();
            // The mouse's cursor cell, marked as the original marks it: the move marker on a cell
            // the actor can walk to (RenderWorldView @0x22069; the original's combat_arena_resolve_menu_action @0x626ca). Touch sets it itself.
            if (_pointer != null && _pointer.IsPresent && AFightIsRunning()) {
                Vector3? floor = _interaction?.HoverGroundPoint();
                _setCursorCell?.Invoke(floor.HasValue ? _cellAtPoint?.Invoke(floor.Value) : null, false);
            }
            if (EnhancedCombatActive) {
                // The Enhanced HUD's ledger and medallion replace the parchment and its portrait.
                _combatPanel.Show(null);
                _combatPanel.ShowPortrait(-1);
                return;
            }
            var content = _combatPanelContent(
                hovered?.RosterSlot ?? -1, hovered.HasValue && hovered.Value.PartyMember);
            _combatPanel.Show(content.Lines, content.Rules);

            // *** THE FACE IN THE HUD IS WHOEVER IS ACTING. *** The stats-panel routine draws it,
            // and the travel HUD's own three portraits are not drawn during a fight at all -- see
            // ActorStatsPanel.PortraitImage. A fight with no acting party member (a monster's turn)
            // hides it, which is what the original's actorNumber_ guard does.
            int head = _actingHeadId?.Invoke() ?? -1;
            _combatPanel.ShowPortrait(head);
            _partyHeads?.SetVisible(head < 0 && !(_inCombat?.Invoke() ?? false));
        }

        // The HEADS.BMX frame for whoever is acting, or -1. Set with the other combat seams.
        private System.Func<int> _actingHeadId;

        internal void SetActingHeadSeam(System.Func<int> head) => _actingHeadId = head;

        /// <summary>
        /// <c>post_dispatch</c> — the world loop's own exit test (<c>MainGameLoop</c> @0x6c1da).
        /// </summary>
        /// <remarks>
        /// <b>Any non-zero party-down state ends the loop</b>, and the original answers by returning
        /// mode 6, which <c>main()</c> turns straight into the main menu
        /// (<c>_main</c> @0x21645: <c>if (mode == 6) mode = UI_showMainMenu(0)</c>). So the
        /// destination is the original's, not a design choice.
        ///
        /// <para><b>Last in Update because it is last there</b> — the drivers, the ambient tick and
        /// the descent all get their iteration before the loop is allowed to end.</para>
        ///
        /// <para><b>And it must not fire mid-fall.</b> The original's descent is one call that runs
        /// the whole drop, flags the party and plays its landing dialog before <c>post_dispatch</c>
        /// is reached; ours spreads the same drop over
        /// <see cref="GameData.Resources.World.PitDescent.DescentSteps"/> frames, so exiting the
        /// moment the flag is set would cut the fall off at its first frame and swallow the dialog
        /// that explains it.</para>
        ///
        /// <para>The one-shot latch clears itself whenever the state reads
        /// <see cref="PartyDownState.Standing"/> again, which is what loading or starting a game
        /// does — so a second wipe in a later session exits the same way.</para>
        /// </remarks>
        /// <summary>
        /// What holds the game-over exit back: a fall still dropping, a fight still running, or a
        /// dialog still up — the line that ended the fight is modal in the original, and the world
        /// loop's exit comes after it (runCombatEncounter @0x62aaa, the original's MainGameLoop @0x6c1da; TASK-1096).
        /// </summary>
        /// <summary>
        /// Whether the movement keys walk the party this frame. A dialog that has started but not
        /// yet raised its input layer holds them too: the original polls input only after the
        /// hotspot pass returns (MainGameLoop @0x6c1da), and its dialogs block (dispatchTriggers_phase1 @0x73a39 and dispatchTriggers_phase2 @0x73b57; TASK-1112).
        /// </summary>
        internal static bool PartyMayMove(bool travelling, bool lifting, bool clickRunning, int dialogsPlaying,
            bool locationOpen = false) =>
            travelling && !lifting && !clickRunning && dialogsPlaying == 0
            // A location runs inside the dispatch pass in the original (townTrigger_phase2 @0x7455b): from the
            // moment its loop starts, before its fade covers the world, no step is read (TASK-1110).
            && !locationOpen;

        /// <summary>
        /// The HUD reads no button while a world click's handler runs or a location is opening: the
        /// original runs both inside the hotspot dispatch pass (townTrigger_phase2 @0x7455b) before its loop
        /// polls input again (MainGameLoop @0x6c1da). Options clicked between the waterfall's Yes and its scene
        /// opened the menu, and a save from it left the scene without its picture.
        /// </summary>
        internal static bool HudTakesAction(bool clickRunning, bool locationOpen) =>
            !clickRunning && !locationOpen;

        internal static bool PartyDownExitHolds(bool falling, bool fightRunning, int dialogsPlaying) =>
            falling || fightRunning || dialogsPlaying > 0;

        private void EndTheLoopIfThePartyIsDown() {
            if (_gameSession == null
                || !PartyDownState.EndsTheLoop(_gameSession.PartyDeathState)) {
                _partyDownExitStarted = false;
                return;
            }
            if (_partyDownExitStarted || PartyDownExitHolds(_movement?.IsFalling ?? false, AFightIsRunning(),
                    _gameSession.DialogsPlaying)) {
                return;
            }
            _partyDownExitStarted = true;
            LeaveTheWorldPartyDownAsync().Forget();
        }

        private BakAgain.Core.Services.PartyUpkeepService _afflictionUpkeep;

        /// <summary>
        /// Plays an affliction announcement the clock queued while the party walked or a dialog skipped
        /// time — see <see cref="BakAgain.Core.Services.PartyUpkeepService.PlayAnnouncementsAsync"/>.
        /// Held while a fight runs, where the original never reaches the hourly tick.
        /// </summary>
        private void TellQueuedAfflictions() {
            if (AFightIsRunning()) {
                return;
            }
            _afflictionUpkeep ??= _resolver?.Resolve(typeof(BakAgain.Core.Services.PartyUpkeepService))
                as BakAgain.Core.Services.PartyUpkeepService;
            // Tied to the screen's lifetime: this is fire-and-forget, so without a token a
            // torn-down announcement leaves _announcing true and every later rest waits on it.
            TellQueuedAfflictions(_afflictionUpkeep, _gameSession, _dialogManager, destroyCancellationToken);
        }

        /// <summary>
        /// One world-loop look at the queued announcements: plays them if there are any.
        /// </summary>
        /// <returns>Whether it started playing them.</returns>
        internal static bool TellQueuedAfflictions(BakAgain.Core.Services.PartyUpkeepService upkeep,
            GameSession session, IDialogManager dialogs, System.Threading.CancellationToken cancellationToken) {
            upkeep?.QueueSkillNotice();
            upkeep?.QueueConditionNotices();   // after the skill notice, as the original game plays bit 0 first
            if (upkeep == null || upkeep.PendingAnnouncements.Count == 0) {
                return false;
            }
            // *** NOT OVER A DIALOG THAT IS STILL PLAYING. *** The original plays a hotspot's text
            // modally inside the passes — a Bloc wall's in the activate pass (dispatchTriggers_phase1 @0x73a39), a
            // Dial's in the dispatch pass — and advances the clock for the step only after
            // them (MainGameLoop @0x6c1da), so the hour's "Locklear yawned" (gstate_hourly_tick @0x4291e) follows the
            // text. Ours plays fire-and-forget while the step is charged at once; shown now, the yawn
            // replaced the text 5-13 ms after it went up (TASK-911). A dialog's own time skip is spent
            // when it is dismissed (ExecuteDialog @0x494bb), so its announcements wait for it too.
            if (session != null && session.DialogsPlaying > 0) {
                return false;
            }
            upkeep.PlayAnnouncementsAsync(dialogs, cancellationToken).Forget();
            return true;
        }

        /// <summary>
        /// <b>Exactly 1 speaks; 2 does not.</b> the original's <c>MainGameLoop</c> @0x6c1da tests <c>== 1</c>, not
        /// non-zero: the pit and the arena's last kill write 2 precisely because each has already
        /// shown a dialog of its own, and widening the test doubles the message.
        /// </summary>
        private async UniTaskVoid LeaveTheWorldPartyDownAsync() {
            try {
                if (PartyDownState.PlaysTheNoticedDialog(_gameSession.PartyDeathState)) {
                    await _dialogManager.ShowById(PartyDownState.NoticedDialogId);
                }
                var flow = _resolver?.Resolve<BakAgain.Core.Services.IGameFlow>();
                if (flow == null) {
                    _logger?.LogError("Party is down but no IGameFlow to leave the world with.");
                    _partyDownExitStarted = false;
                    return;
                }
                // *** WAIT FOR A FLOW THAT IS ALREADY RUNNING; NEVER LET IT SWALLOW THE GAME-OVER. ***
                // GameFlow ignores a second flow while one runs, and returns as if it had done it. A
                // zone change the party walked onto as it went down (forum p89: a Zone hotspot's
                // dialog, then dialog 0x145) took the flow first, the main menu was dropped, and the
                // dead party walked on with every hotspot silenced, saved, and kept playing.
                await UniTask.WaitUntil(() => !flow.Busy, cancellationToken: destroyCancellationToken);
                await flow.ShowMainMenu();
                // The exit is done; the latch only means "an exit is in flight". A down state seen
                // again later (a down save loaded) has to end the loop again, not be ignored.
                _partyDownExitStarted = false;
            } catch (System.Exception failure) {
                // *** A FAULT HERE MUST NOT COST THE GAME-OVER PERMANENTLY. *** This is
                // fire-and-forget behind a one-shot latch, and the latch only clears when the state
                // reads Standing again — which a downed party never does. So without this, ANY
                // fault inside the exit leaves the player walking a party that has already lost,
                // able to camp, heal and save, with no way back (TASK-617). Clearing the latch lets
                // the next frame try again instead.
                if (!RetriesAfter(failure)) {
                    throw;
                }
                _logger?.LogError(
                    "Party-down exit failed ({Failure}); clearing the latch so the next frame retries.",
                    failure);
                _partyDownExitStarted = false;
            }
        }

        /// <summary>
        /// Whether a failed party-down exit should be retried on the next frame.
        /// </summary>
        /// <remarks>
        /// <b>Cancellation is not a failure to retry.</b> A cancelled exit means the screen is being
        /// torn down underneath the transition, so re-arming would spin against a dying object; the
        /// latch is left set and the cancellation propagates. Everything else is a fault the player
        /// should not be punished for, and re-arming costs one frame.
        /// </remarks>
        internal static bool RetriesAfter(System.Exception failure) =>
            !(failure is System.OperationCanceledException);

        // The map gave way to a fight that started on it; the original's map loop resumes after the
        // fight (map_runFullMapLoop @0x6d49f), so the map comes back once the travel view owns input again.
        private void ReopenTheMapAfterAFight() {
            if (_overheadMap == null || !_overheadMap.ReopenAfterFight || AFightIsRunning()
                || _travelHost == null || !_travelHost.IsInputActive) {
                return;
            }
            _overheadMap.ReopenAfterFight = false;
            _navigator.Push(_overheadMap).Forget();
        }

        /// <summary>The same reopen, awaited under the fade's black so the map is up before the world shows.
        /// Waits a few frames for the combat menus to let go of the stack; past that, Update's reopen takes it.</summary>
        internal async UniTask ReopenTheMapUnderBlackAsync() {
            for (int frame = 0; frame < 30 && _overheadMap != null && _overheadMap.ReopenAfterFight; frame++) {
                if (!AFightIsRunning() && _travelHost != null && _travelHost.IsInputActive) {
                    _overheadMap.ReopenAfterFight = false;
                    await _navigator.Push(_overheadMap);
                    return;
                }
                await UniTask.Yield();
            }
        }

        // Enhanced combat implies the full-screen view in a fight, whatever the travel switch says.
        // The arena stays framed until it is LEFT, not until the fight ends in the code: its outcome line and the
        // fade out still show it, and switching there drew the Classic arena full-screen (forum p=54).
        private bool WantFullScreen() =>
            EnhancedArenaOnScreen()
            || (GameOptions.IsOn(EnhancedFeature.FullScreenTravel) && !ArenaOnScreen());

        // *** THE FIGHT ENDS BEFORE ITS ARENA DOES. *** Combat.Leave runs before the outcome line
        // and the fade (HotspotService.EndCombat), but the original changes the view and hands the
        // travel controls back only under black, when the arena is left. Everything that asks
        // "is the arena what the player sees" asks this, not AFightIsRunning (forum p=54, TASK-1096).
        private bool ArenaOnScreen() => AFightIsRunning() || (_arenaShown?.Invoke() ?? false);

        // The Enhanced arena keeps its full window until it is left, as the Classic one keeps its frame.
        private bool EnhancedArenaOnScreen() =>
            EnhancedCombatActive
            || (!AFightIsRunning() && (_arenaShown?.Invoke() ?? false)
                && GameOptions.IsOn(EnhancedFeature.Combat));

        internal bool WantsFullScreen => WantFullScreen();

        /// <summary>Whether the travel view is drawn full-screen right now (the harness reads it).</summary>
        internal bool FullScreenShown => _fullScreenShown;

        internal bool TravelBlockedByTheArena => ArenaOnScreen();

        internal bool CombatChromeShown => _combatChromeShown;

        // Under the outcome line the original redraws the last actor's stat panel
        // (combat_arena_redraw_hud_bufs?(0, 1), the original's runCombatEncounter @0x62aaa and @0x6128e) until the arena is left.
        internal bool HoldsTheLastStatsPanel => !AFightIsRunning() && ArenaOnScreen();

        // Also held while the arena plays an attack or a spell: the original draws the panel only
        // between them, so a cast's cost shows after its effect, with the damage (TASK-1107 D1;
        // The original's Cast_Spell @0x6850c the effect the bill). The Enhanced HUD holds the same way.
        internal bool HoldsTheStatsPanel => HoldsTheLastStatsPanel || (_arenaBusy?.Invoke() ?? false);

        /// <summary>A fight is running and the Enhanced combat interface is on (TASK-972).</summary>
        /// <remarks>Latched per turn once the fight's turn seam is set: turning the switch off mid-fight
        /// reverts at the next turn (<see cref="BakAgain.UI.Combat.Enhanced.EnhancedCombatHudHost.Decide"/>).</remarks>
        internal bool EnhancedCombatActive => _combatHud != null && _combatTurn != null
            ? _combatHud.Decide(GameOptions.IsOn(EnhancedFeature.Combat), AFightIsRunning(), _combatTurn())
            : GameOptions.IsOn(EnhancedFeature.Combat) && AFightIsRunning();

        /// <summary>
        /// <b>The world loop cannot end while a fight is on the field.</b>
        /// </summary>
        /// <remarks>
        /// In the original the question does not arise: the arena is a nested call inside the world
        /// loop, so <c>post_dispatch</c> is not reached until it has returned and torn itself down.
        /// Our fight runs beside this per-frame Update, and a party wiped out in the arena sets the
        /// byte DURING it — so without this the menu comes up over a live combat screen, which is
        /// exactly what a play-through produced.
        ///
        /// <para>Waiting rather than ending the fight from here: settling an encounter is the
        /// combat layer's job and it already does it (<c>HotspotService.EndCombat</c>). This only
        /// has to let it finish.</para>
        /// </remarks>
        private bool AFightIsRunning() =>
            _inCombat != null
                ? _inCombat()
                : World?.FightInProgress ?? false;

        // Update runs every frame and the exit is asynchronous, so without this the menu
        // transition would be started once per frame until it completed.
        private bool _partyDownExitStarted;

        // ---- The Wooden Chest's lift (the original game itemUse_cameraRaiseAnim, the original's inventoryScreen_run @0x546f3) ----

        private bool _lifting;

        /// <summary>The Wooden Chest's lift sound (<c>audio_sound_play(0xc, 0, 0)</c>).</summary>
        private const int LiftCue = 0x0c;

        /// <summary>
        /// The camera rises 0x1194 world units and back down, held 35 frames at the top, one height
        /// per original frame; left/right turn it and up/down tilt it while it is up, and it is put
        /// back exactly as it was (<c>*pCameraEntity = savedCamera</c>).
        /// </summary>
        /// <remarks>
        /// Paced at the rate measured in the original, about 11 s in all
        /// (<see cref="GameData.Resources.World.CameraLift.MeasuredSecondsPerStep"/>).
        /// </remarks>
        private async UniTaskVoid LiftCameraAsync() {
            BakAgain.World.WorldRuntime world = World;
            Camera cam = world?.WorldCamera;
            if (cam == null || world.Movement == null) {
                return;
            }
            _lifting = true;
            world.Movement.CameraSuspended = true;
            Vector3 basePosition = cam.transform.position;
            Quaternion baseRotation = cam.transform.rotation;
            float yaw = 0f, pitch = 0f;   // BaK angle units, added to the start pose
            BakAgain.Audio.MenuSoundService.Instance?.Play(LiftCue);
            var frame = System.TimeSpan.FromSeconds(GameData.Resources.World.CameraLift.MeasuredSecondsPerStep);
            try {
                foreach (int height in GameData.Resources.World.CameraLift.Heights(
                    GameData.Resources.World.CameraLift.WoodenChestAmplitude,
                    GameData.Resources.World.CameraLift.WoodenChestApexHold)) {
                    Vector2 move = _gameplay?.Move ?? Vector2.zero;
                    if (move.x < -0.5f) {
                        yaw += GameData.Resources.World.CameraLift.TurnStep;
                    } else if (move.x > 0.5f) {
                        yaw -= GameData.Resources.World.CameraLift.TurnStep;
                    } else if (move.y > 0.5f) {
                        pitch = Mathf.Max(pitch - GameData.Resources.World.CameraLift.PitchStep,
                            GameData.Resources.World.CameraLift.PitchMin);
                    } else if (move.y < -0.5f) {
                        pitch = Mathf.Min(pitch + GameData.Resources.World.CameraLift.PitchStep,
                            GameData.Resources.World.CameraLift.PitchMax);
                    }
                    const float degreesPerBakUnit = 360f / 65536f;
                    cam.transform.position = basePosition
                        + Vector3.up * (height / BakAgain.World.Converters.BakCoordinateConverter.WorldScale);
                    // Positive BaK yaw turns left (counter-clockwise from above).
                    cam.transform.rotation = Quaternion.AngleAxis(-yaw * degreesPerBakUnit, Vector3.up)
                        * baseRotation * Quaternion.AngleAxis(-pitch * degreesPerBakUnit, Vector3.right);
                    await UniTask.Delay(frame, DelayType.DeltaTime);
                    if (this == null) {
                        return;
                    }
                }
            } finally {
                if (cam != null) {
                    cam.transform.SetPositionAndRotation(basePosition, baseRotation);
                }
                world.Movement.CameraSuspended = false;
                world.Movement.SyncToCamera();
                _lifting = false;
            }
        }

        private TouchControlsView _touchControls;
        private readonly TouchHoldDetector _touchHold = new TouchHoldDetector();
        private int _touchPressSerial;
        private CombatTouchTargeting _touchTargeting;
        private bool _touchFightWasRunning;

        // A fight played by touch: the battlefield tap places the combat cursor.
        // Not in an Enhanced combat turn: its HUD and controller own the fight (TASK-972).
        private bool TouchFight() =>
            TouchInputState.Instance != null && AFightIsRunning() && !EnhancedCombatActive
            && _pointer != null && _pointer.CanPoint && !_pointer.IsPresent;

        // ---- The combat cursor (owner's choice, 2026-10-01) -----------------------------------

        private CombatCursor _combatCursor;
        private int _cursorHeldAction = -1;
        private float _cursorRepeatIn;
        private const float CursorRepeatDelay = 0.38f;   // the arrows' own dead time (ClassicMovementDriver)
        private const float CursorRepeatInterval = 1f / 8.84f;

        // Through the world viewport, as the ground pick goes the other way: the arena camera
        // renders into a texture, so its own WorldToScreenPoint is not the screen.
        private Vector2? CellOnScreen(int column, int row) =>
            _cellWorld?.Invoke(column, row) is Vector3 world ? _interaction?.ScreenPointOfGround(world) : null;

        /// <summary>
        /// The pad moves a cell cursor (held: the arrows' dead time, then repeats); the cell under it
        /// drives the same hover path a mouse would — its ring and the Thrust/Swing preview — and
        /// picks the side bar's buttons.
        /// </summary>
        private void HandleTouchCursor() {
            TouchInputState touch = TouchInputState.Instance;
            if (touch == null || !TouchFight()) {
                _combatCursor = null;
                return;
            }
            if (_combatCursor == null) {
                _combatCursor = new CombatCursor(CellOnScreen);
                _combatCursorSeated = false;
            }
            // Seat it on the acting character the first time there is one: during the fight's
            // opening text nobody is acting yet, and the cursor started in the arena's corner.
            if (!_combatCursorSeated && _actingCell?.Invoke() is (int ac, int ar)) {
                _combatCursor.Cell = (ac, ar);
                _combatCursorSeated = true;
            }
            int held = touch.TakeTouchAction();   // a quick tap still steps the cursor once
            if (held != _cursorHeldAction) {
                _cursorHeldAction = held;
                _cursorRepeatIn = CursorRepeatDelay;
                StepCursor(held);
            } else if (held >= 0) {
                _cursorRepeatIn -= Time.unscaledDeltaTime;
                if (_cursorRepeatIn <= 0f) {
                    StepCursor(held);
                    _cursorRepeatIn += CursorRepeatInterval;
                }
            }
            (int c, int r) = _combatCursor.Cell;
            Vector2? point = CellOnScreen(c, r);
            (int RosterSlot, bool PartyMember)? occupant = point.HasValue ? _interaction?.CombatantAtScreenPoint(point.Value) : null;
            bool waiting = _awaitingTarget?.Invoke() ?? false;
            // An enemy offers Thrust/Swing; a party member offers nothing — unless a spell or item is
            // waiting for a target, which may well be a friend (a heal).
            bool target = occupant.HasValue && (!occupant.Value.PartyMember || waiting);
            touch.CombatHoverScreenPoint = occupant.HasValue ? point : null;
            _setCursorCell?.Invoke((c, r), true);
            // Nobody acting (the fight's opening text, the enemies' turns): no Thrust or Move to offer.
            bool someoneActs = _actingCell?.Invoke() != null;
            touch.CursorContext = !someoneActs ? CursorContext.None
                : target ? CursorContext.Target
                : occupant.HasValue ? CursorContext.None
                : CursorContext.Ground;
            touch.AwaitingTarget = waiting;
            touch.CastAccepted = waiting && (_castAcceptedAt?.Invoke(c, r) ?? true);
            touch.MoveAccepted = !waiting && (_moveAcceptedAt?.Invoke(c, r) ?? true);
        }

        private System.Func<int, int, bool> _castAcceptedAt;
        private bool _combatCursorSeated;
        private System.Func<int, int, bool> _moveAcceptedAt;

        private void StepCursor(int padAction) {
            Vector2 dir = padAction switch {
                ActionMoveForward => Vector2.up,
                ActionMoveBackward => Vector2.down,
                ActionTurnLeft => Vector2.left,
                ActionTurnRight => Vector2.right,
                _ => Vector2.zero,
            };
            if (dir != Vector2.zero) {
                _combatCursor.Step(dir);
            }
        }

        /// <summary>
        /// Inspect on touch: the combatant under the combat cursor, at once — the same primary
        /// "click" the mouse would give it. With nobody there the press does nothing, rather than
        /// staying armed for the next Thrust to complete (TASK-824). Off a touch fight it stays
        /// armed and waits for a click as before.
        /// </summary>
        /// <returns>True when touch handled the press (so nothing stays armed).</returns>
        internal bool InspectAtTouchCursor() {
            if (!TouchFight() || _combatCursor == null) {
                return false;
            }
            (int c, int r) = _combatCursor.Cell;
            if (CellOnScreen(c, r) is Vector2 point
                && _interaction?.CombatantAtScreenPoint(point) is (int slot, bool party)) {
                _hotspotTarget?.Invoke(slot, party, true);
            }
            return true;
        }

        // The Move / Cast-here button: the mouse's ground click, on the cursor's cell.
        private void GroundClickAtCursor() {
            if (_combatCursor != null && _cellWorld?.Invoke(_combatCursor.Cell.Column, _combatCursor.Cell.Row) is Vector3 floor) {
                _hotspotGround?.Invoke(floor);
            }
        }

        // A selection must not outlive its fight: the next fight's hover would read a stale point.
        private void ClearTouchTargetingAfterAFight() {
            bool running = AFightIsRunning();
            if (_touchFightWasRunning != running) {
                TouchInputState.Instance?.ForgetCombatPreview();
            }
            _touchFightWasRunning = running;
        }

        /// <summary>
        /// Travel: a still finger is the right-click — the REQ element under it gets its
        /// SecondaryAction, and the finger's release is eaten so it does not also click.
        /// </summary>
        private void HandleTouchLongPress() {
            TouchInputState touch = TouchInputState.Instance;
            if (touch == null || _touchControls == null || AFightIsRunning() || _look?.Dragging == true) {
                // Not ticked here, so a release in these frames would never be seen: an unfinished
                // press must not become an instant long-press on the next tap.
                _touchHold.Reset();
                return;
            }
            // The finger as UI Toolkit's own events report it: the polled pointer never saw a held
            // finger on the owner's phone (2026-09-30). Every new press starts the detector afresh.
            if (_touchControls.PressSerial != _touchPressSerial) {
                _touchPressSerial = _touchControls.PressSerial;
                _touchHold.Reset();
            }
            if (!_touchHold.Tick(_touchControls.TouchDown, _touchControls.TouchPosition, Time.realtimeSinceStartup)) {
                return;
            }
            int? id = ReqActionOf(_touchControls.TouchTarget);
            if (id.HasValue && TouchInputState.LongPressApplies(id.Value)) {
                touch.SuppressSelectFor = id;   // that element's release must not also click
                _ = SecondaryAction(id.Value);
            }
        }

        /// <summary>
        /// Enhanced free look (spec 2026-10-08 §4): a right-drag (a finger on touch) on the world turns
        /// the party's real heading and pitches the view. Off, or in a fight, it does nothing.
        /// </summary>
        /// <summary>Enhanced combat: the look gesture orbits the arena camera around the board instead.</summary>
        internal void TickCombatCamera(BakAgain.World.WorldRuntime world, System.Func<Vector2, bool> startsOnWorld) {
            _combatCamera ??= new CombatCameraInput(_pointer, _enhancedLayout, _combatLayout);
            _combatCamera.Tick(EnhancedCombatActive && world != null, startsOnWorld,
                world != null ? world.OrbitArena : null, world != null ? world.ZoomArenaAt : (System.Action<float, Vector2>)null);
            // The arrow keys pan a close view across the board (owner, 2026-11-01), or the keys the player
            // moved it to (TASK-1080). Its own binding, not the move axis: that one carries WASD too, and A
            // and D are Auto and Defend.
            _combatKeys ??= _resolver?.Resolve(typeof(BakAgain.UI.InputCore.ICombatOverlayInput))
                as BakAgain.UI.InputCore.ICombatOverlayInput;
            if (EnhancedCombatActive && world != null && _combatKeys != null) {
                Vector2 pan = _combatKeys.Pan;
                if (pan.x != 0f || pan.y != 0f) {
                    world.PanArena(pan.x, pan.y, Time.unscaledDeltaTime);
                }
            }
        }

        internal void SetPointerForTest(IPointer pointer) => _pointer = pointer;

        private BakAgain.UI.InputCore.ICombatOverlayInput _combatKeys;

        // The Enhanced swing (TASK-1072) on its own binding, the middle button unless the player moved it
        // (TASK-1080): a key works as well as a button, aimed by the pointer over the world view.
        private void TickSwing() {
            _combatKeys ??= _resolver?.Resolve(typeof(BakAgain.UI.InputCore.ICombatOverlayInput))
                as BakAgain.UI.InputCore.ICombatOverlayInput;
            // Not gated on the travel layer: the fight's own layer is on top then. The pick is the gate:
            // all documents share one panel, so anything over the view (a dialog, a screen) is picked first.
            if (_combatKeys?.SwingPressed == true && _pointer != null && StartsOnWorld(_pointer.ScreenPosition)) {
                EnhancedCombatClick(isPrimary: false, _pointer.ScreenPosition, middle: true);
            }
        }

        private void TickMouseLook(bool travelling) {
            TickCombatCamera(World,
                StartsOnWorld);
            bool lookOn = travelling && _movement != null && _gameSession != null
                && GameOptions.IsOn(EnhancedFeature.MouseLook);
            Vector2 look = _look?.Tick(lookOn, StartsOnWorld) ?? Vector2.zero;
            if (look != Vector2.zero) {
                _movement.ApplyLook(look.x, look.y, _enhancedLayout.PitchMaxDegrees);
            }
            SetLookCursor(_look != null && _look.Dragging ? _look.DragStart
                : _combatCamera != null && _combatCamera.Dragging ? _combatCamera.DragStart : (Vector2?)null);
            // The battle camera is level in the original, and look switched off is the faithful view.
            if ((AFightIsRunning() && !EnhancedCombatActive) || !GameOptions.IsOn(EnhancedFeature.MouseLook)) {
                _movement?.LevelLook();
            }
        }

        // The press landed on the 3D view rather than on the HUD: nothing picked, or the world's own
        // elements (in full-screen, hotspot_192 is stretched over the window, under the HUD).
        private bool StartsOnWorld(Vector2 screen) {
            IPanel panel = _document?.rootVisualElement?.panel;
            if (panel == null) {
                return false;
            }
            Vector2 panelPos = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
            VisualElement picked = panel.Pick(panelPos);
            if (picked == null || picked.name == "WorldViewport" || picked.name == "WorldViewportFullWindow") {
                return true;
            }
            for (VisualElement el = picked; el != null; el = el.parent) {
                if (el.name == $"hotspot_{ActionWorldViewport}") {
                    return true;
                }
            }
            return false;
        }

        // The screen went away mid-drag: the software cursor must not stay hidden (InGameScreen is
        // ICursorManager.Hide's only caller). No warp — the drag's screen is gone.
        private void RestoreLookCursor() {
            if (!_lookCursorHidden) {
                return;
            }
            _lookCursorHidden = false;
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            (_resolver?.Resolve(typeof(BakAgain.UI.Cursor.ICursorManager)) as BakAgain.UI.Cursor.ICursorManager)?.Show();
        }

        private Vector2 _lookDragStart;

        // Hide and lock the cursor for a look or an orbit drag, or the screen's edge ends the turn (forum
        // p=204); on release put it back where the drag began. Null: no drag.
        private void SetLookCursor(Vector2? dragStart) {
            bool dragging = dragStart.HasValue;
            if (dragging == _lookCursorHidden) {
                return;
            }
            _lookCursorHidden = dragging;
            var cursor = _resolver?.Resolve(typeof(BakAgain.UI.Cursor.ICursorManager)) as BakAgain.UI.Cursor.ICursorManager;
            if (dragging) {
                _lookDragStart = dragStart.Value;
                cursor?.Hide();
                if (_pointer != null && _pointer.IsPresent) {   // a finger has nothing to lock
                    UnityEngine.Cursor.lockState = CursorLockMode.Locked;
                }
            } else {
                UnityEngine.Cursor.lockState = CursorLockMode.None;
                cursor?.Show();
                if (_pointer == null || !_pointer.IsPresent) {
                    return;   // touch: no cursor to restore
                }
                // The software cursor goes back through its own warp (CursorManager.WarpTo).
                cursor?.WarpTo(BakAgain.Graphics.CanonicalConversion.ScreenToCanonical(_lookDragStart,
                    new Vector2(Screen.width, Screen.height), BakAgain.UI.CanonicalStage.Find(_document?.rootVisualElement)));
                // The OS pointer too, or its next move reclaims the cursor at the drag's far end.
                _pointer.WarpOsPointer(_lookDragStart);
            }
        }

        // The REQ action of an element or its nearest named ancestor (hotspot_N / imagebutton_N).
        private static int? ReqActionOf(VisualElement element) {
            for (VisualElement el = element; el != null; el = el.parent) {
                string n = el.name ?? string.Empty;
                foreach (string prefix in new[] { "hotspot_", "imagebutton_" }) {
                    if (n.StartsWith(prefix) && int.TryParse(n.Substring(prefix.Length), out int id)) {
                        return id;
                    }
                }
            }
            return null;
        }

        // Left-click / key dispatch.
        public void PrimaryAction(int menuEntryActionId) {
            if (menuEntryActionId == ActionWorldViewport && ((_look != null && _look.ConsumeClick())
                    || (_combatCamera != null && _combatCamera.ConsumeClick()))) {
                return;   // the release of a touch look-drag
            }
            if (menuEntryActionId == ActionWorldViewport && !TakesViewportClick()) {
                return;   // the release of a press the screen above took
            }
            if (RefusedDuringAFight(menuEntryActionId)) {
                return;
            }
            if (!HudTakesAction(_interaction?.Busy ?? false, _locations?.IsOpen ?? false)) {
                return;
            }
            switch (menuEntryActionId) {
                case ActionMoveForward:
                    if (_movementDriver?.TapGlide(menuEntryActionId) != true) {
                        _movement?.MoveForward();
                    }
                    break;
                case ActionMoveBackward:
                    if (_movementDriver?.TapGlide(menuEntryActionId) != true) {
                        _movement?.MoveBackward();
                    }
                    break;
                case ActionTurnLeft:
                    if (_movementDriver?.TapGlide(menuEntryActionId) != true) {
                        _movement?.TurnLeft();
                    }
                    break;
                case ActionTurnRight:
                    if (_movementDriver?.TapGlide(menuEntryActionId) != true) {
                        _movement?.TurnRight();
                    }
                    break;
                case ActionFollowRoad:
                    ToggleFollowRoad();
                    break;
                case ActionMap:
                    // The overhead map — the same world from above, in the same chrome. Pushed, so
                    // this screen hides and releases the world camera before that one claims it.
                    if (_overheadMap != null) {
                        _navigator.Push(_overheadMap).Forget();
                    }

                    break;
                case ActionFullMap:
                    // F: no button on REQ_MAIN, but the world loop acts on the scancode anyway and
                    // runs UI_full_map (MainGameLoop @0x6c1da) — TASK-797.
                    OverheadMapScreen.OpenFullMapAsync(
                        _resolver?.Resolve<BakAgain.UI.FullMap.FullMapView>(), _gameSession, _resources,
                        _navigator, this).Forget();
                    break;
                case ActionCastSpell:
                    // The button is already greyed out when nobody can cast (see the enable pass
                    // above), so reaching here means the party has a caster.
                    if (_castScreen != null) {
                        // Opening the cast screen unloads the world's sounds, which stops a voice
                        // still sounding (Load_spells @0x66700; TASK-1128 row 4).
                        BakAgain.Audio.AmbientSoundDriver.Instance?.StopPlaying();
                        _castScreen.PushAsync(_navigator).Forget();
                    }

                    break;
                case ActionBookmark:
                    SaveBookmark();
                    break;
                case ActionEncamp:
                    // *** NOTHING IN VIEW, OR THE PANEL DOES NOT OPEN AT ALL. *** UI_Encamp's first
                    // act is `if (anyHostileActorInView_impl()) ExecuteDialog(0x65, 1);` and a
                    // return — no dial, no rest, no time passed (UI_Encamp @0x703d0). Measured against
                    // the original on dir.G01/SAVE13: it refused with that line where we rested the
                    // party down to 7/55, 3/40 and 27/60 health with no stamina and no rations left.
                    // Resolved lazily for the reason the interaction handlers above are.
                    if (World?.CampIsWatched() == true) {
                        _dialogManager?.ShowById(
                            (int)GameData.Resources.World.CampRefusal.WatchedDialogId).Forget();
                        break;
                    }
                    //
                    // Opened directly, NOT pushed on the navigator: the camp panel covers the 3D
                    // viewport and the HUD stays visible around it, exactly as in the original. A
                    // Push would hide this screen (one shown at a time) and take the portraits,
                    // compass and buttons with it — which is the bug this replaced.
                    _campMenu?.Open();
                    break;
                case ActionOptions:
                    // Push the in-game menu (REQ_OPT1) onto the screen stack. Its MenuLayerHost pushes
                    // a NavigableLayer that becomes the input stack's resolved target, so
                    // TravelLayerHost.IsInputActive goes false and the party stops while it's up.
                    // (This travel screen itself isn't stack-managed until migration step 3, so the
                    // menu is the stack's first entry; its Cancel pops back to nothing-hidden.)
                    _navigator.Push(_inGameMenu).Forget();
                    break;
                case ActionPartyMember1:
                case ActionPartyMember2:
                case ActionPartyMember3: {
                    // Portrait click or 1-3 → that member's inventory (MainGameLoop @0x6c1da,
                    // inventoryScreen_run(NULL, slot+1, 0)); with Shift held, the character
                    // sheet (MainGameLoop @0x6c1da). A right-click arrives as SecondaryAction.
                    int slot = menuEntryActionId - ActionPartyMember1;
                    if (BakAgain.UI.InputCore.InputDriver.ShiftHeld) {
                        if (slot < _gameSession.ActivePartyIndices.Length) {
                            _characterSheet?.RunAsync(slot).Forget();
                        }
                    } else if (_inventoryMenu != null && _inventoryMenu.SetMember(slot)) {
                        _navigator.Push(_inventoryMenu).Forget();
                    }
                    break;
                }
                case ActionWorldViewport:
                    if (_pointer != null && EnhancedCombatClick(true, _pointer.ScreenPosition)) {
                        break;
                    }
                    if (TouchFight() && (_touchControls?.BarsShown ?? false)) {
                        // A tap puts the cursor on that cell; the side bar's buttons act on it. With no
                        // room for the bars (4:3 or squarer) the tap is the mouse's click (TASK-1255).
                        if (_combatCursor != null && _interaction?.GroundPointAtScreenPoint(_pointer.ScreenPosition) is Vector3 tapped
                            && _cellAtPoint?.Invoke(tapped) is (int tc, int tr)) {
                            _combatCursor.Cell = (tc, tr);
                        }
                        break;
                    }
                    _interaction?.HandleClick(isPrimary: true).Forget();
                    break;
                default:
                    _logger.LogDebug("InGameScreen unhandled primary action {ActionId}.", menuEntryActionId);
                    break;
            }
        }

        /// <summary>The middle button on the world view: an Enhanced fight's swing; nothing elsewhere,
        /// as in the original, which reads only two buttons.</summary>
        // Right-click help. Matches the original MainGameLoop: each button's right-click shows
        // its DDX help string (ids 223–232). The party portraits and world viewport have no
        // help text in the original, so they fall through.
        public async Awaitable SecondaryAction(int menuEntryActionId) {
            if (menuEntryActionId == ActionWorldViewport && ((_look != null && _look.ConsumeClick())
                    || (_combatCamera != null && _combatCamera.ConsumeClick()))) {
                return;   // the release of a right-drag look
            }
            if (RefusedDuringAFight(menuEntryActionId)) {
                return;
            }
            if (menuEntryActionId == ActionWorldViewport) {
                if (_pointer == null || !EnhancedCombatClick(false, _pointer.ScreenPosition)) {
                    _interaction?.HandleClick(isPrimary: false).Forget();
                }
                return;
            }
            // Right-click / Shift on a portrait opens that member's CHARACTER SHEET where a plain
            // click opens their inventory (MainGameLoop @0x6c1da). The same secondary-click idiom the rest
            // of the game uses: asking about a thing rather than working it.
            if (menuEntryActionId >= ActionPartyMember1
                && menuEntryActionId <= ActionPartyMember1 + 2 && _characterSheet != null) {
                await _characterSheet.RunAsync(menuEntryActionId - ActionPartyMember1).AsTask();

                return;
            }

            int helpId = menuEntryActionId switch {
                ActionMoveForward => 223,
                ActionMoveBackward => 224,
                ActionTurnLeft => 225,
                ActionTurnRight => 226,
                ActionFollowRoad => 227,
                ActionCastSpell => 228,
                ActionEncamp => 229,
                ActionBookmark => 230,
                ActionOptions => 231,
                ActionMap => 232,
                _ => -1,
            };
            if (helpId < 0) {
                return;
            }
            await _dialogManager.ShowById(helpId).AsTask();
        }

        // IMenuStateProvider — the loader queries this to pick the FollowRoad toggle's
        // on/off icon frame.
        //
        // *** IT READS THE MOVEMENT, NOT A LOCAL FLAG. *** Travel ends on its own for several
        // reasons the player did not ask for — a refusal, a fork the party will not choose at, a
        // hotspot firing — so a flag toggled by the click would keep showing "on" for a road the
        // party stopped following some steps ago.
        public bool GetToggleState(int actionId) {
            return actionId == ActionFollowRoad && _movement != null && _movement.IsTravelling;
        }
    }
}
