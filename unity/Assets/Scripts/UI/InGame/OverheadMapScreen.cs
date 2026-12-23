namespace BakAgain.UI.InGame {
    using BakAgain.Core;
    using BakAgain.ResourceManagement;
    using BakAgain.ResourceManagement.Loaders;
    using BakAgain.UI.FullMap;
    using BakAgain.UI.InputCore;
    using BakAgain.UI.Navigation;
    using BakAgain.World;
    using BakAgain.World.Converters;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.World;
    using UnityEngine;
    using UnityEngine.UIElements;
    using VContainer;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    /// <summary>
    /// The overhead map — <c>sub_ovr180_11F</c> (0x6d49f) over <c>REQ_MAP.DAT</c>, opened and closed
    /// by the travel HUD's map button.
    /// </summary>
    /// <remarks>
    /// <b>It is the same world through the same hole in the same chrome, seen from above.</b> There
    /// is no map render and no second camera: showing this screen tips the world camera straight
    /// down (<see cref="LocalMapScreen.TopDownPitch"/>) and lifts it to the remembered zoom; hiding
    /// it hands the camera back to <see cref="PartyMovement.SyncToCamera"/>, which re-derives the
    /// travel pose from the session. The arrows still walk the party, so the movement driver is the
    /// travel screen's own — <see cref="ClassicMovementDriver"/>, held-key repeat and all.
    ///
    /// <para><see cref="LocalMapScreen"/> carries the rules; this class is the wiring.</para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class OverheadMapScreen : ScreenBase, IActionHandler, IScreenInput, IMenuStateProvider {
        // The three portrait ClickAreas REQ_MAP shares with REQ_MAIN. Not in LocalMapScreen.ActionFor
        // because they are not the map's own controls — they do on this screen exactly what they do
        // on the travel HUD.
        private const int ActionPartyMember1 = 2;

        private ILogger _logger;
        private GameSession _session;
        private WorldRuntime _world;
        private IDialogManager _dialogs;
        private IScreenNavigator _navigator;
        private IResourceProviderService _resources;
        private IWorldViewport _worldViewport;
        private CampMenu _campMenu;
        private FullMapView _fullMap;
        private BakAgain.UI.Inventory.InventoryMenu _inventoryMenu;
        private BakAgain.UI.Character.CharacterSheetScreen _characterSheet;
        private IPointer _pointer;
        private IGameplayInput _gameplay;
        private IMapOptionInput _mapOptions;

        private UIDocument _document;
        private UserInterfaceLoader _loader;
        private MenuLayerHost _layerHost;
        private WorldViewportView _worldView;
        private CompassView _compass;
        private PartyHeadsView _partyHeads;
        private ClassicMovementDriver _movementDriver;
        private ArchiveImage _marker;
        private int _markerIcon = -1;
        private bool _zoomUpLive = true;
        private Core.Services.GameClock _clock;
        private FullScreenViewport _fullScreen;
        private EnhancedHudLayout _hud;
        private SpellEffectCaptionView _effectCaption;
        private MapViewControl _view;
        private readonly GameData.Resources.Layout.EnhancedMapLayout _mapLayout = new();
        private readonly GameData.Resources.Layout.EnhancedTravelLayout _travelLayout = new();
        // The camera height on screen, easing to the zoom step; negative until the first frame.
        private float _shownHeight = -1f;
        private (int X, int Y, int Rotation) _partyPose;
        private bool _zoomDownLive = true;

        // The option, read through one property so the camera and the marker can never disagree
        // about which of them is carrying the heading.
        private static bool NorthUp => GameOptions.NorthUpMap;

        private PartyMovement Movement => _world?.Movement;

        private void Awake() {
            _logger = LogManager.LoggerFactory.CreateLogger<OverheadMapScreen>();
            _document = GetComponent<UIDocument>();
            _loader = GetComponent<UserInterfaceLoader>();
            _layerHost = GetComponent<MenuLayerHost>();
            // No SetActive(false) here: the PREFAB is saved inactive (ScreenPrefabsStartInactiveTests
            // enforces it), so this Awake only runs when the navigator shows the screen — and
            // deactivating here would undo that same activation.
        }

        [Inject]
        public void Construct(GameSession session, WorldRuntime world, IDialogManager dialogs,
            IScreenNavigator navigator, IResourceProviderService resources,
            IWorldViewport worldViewport,
            CampMenu campMenu, FullMapView fullMap,
            BakAgain.UI.Inventory.InventoryMenu inventoryMenu,
            BakAgain.UI.Character.CharacterSheetScreen characterSheet,
            IPointer pointer, IGameplayInput gameplay, IMapOptionInput mapOptions,
            ICheatInput cheat, BakAgain.UI.Cheats.ChestCheatScreen cheatChest,
            Core.Services.GameClock clock, Core.Services.PartyUpkeepService upkeep,
            GameData.Resources.Location.PendingTeleport teleport) {
            _clock = clock;
            _teleport = teleport;
            _upkeep = upkeep;
            _cheat = cheat;
            _cheatChest = cheatChest;
            _session = session;
            _world = world;
            _dialogs = dialogs;
            _navigator = navigator;
            _resources = resources;
            _worldViewport = worldViewport;
            _campMenu = campMenu;
            _fullMap = fullMap;
            _inventoryMenu = inventoryMenu;
            _characterSheet = characterSheet;
            _pointer = pointer;
            _gameplay = gameplay;
            _mapOptions = mapOptions;
        }

        // Built while the screen is still invisible. Under Enhanced full-screen the HUD applies only
        // once every REQ element and portrait exists, a few frames after the REQ builds; shown before
        // that, the classic chrome faded in and then snapped to the full-window map. So the fade-in
        // waits for the HUD, or a second at most.
        protected override async UniTask BuildWhileHiddenAsync() {
            _closingForWorldExit = false;
            if (_loader == null) {
                return;
            }
            if (_loader.IsBuilt) {
                AttachContent();
            } else {
                _loader.Built += OnLoaderBuilt;
            }
            _movementDriver = new ClassicMovementDriver(_document, Movement, _gameplay, _pointer,
                zoom: id => Zoom(id == ZoomUpActionId ? LocalMapScreen.MapAction.ZoomUpOneStep
                    : LocalMapScreen.MapAction.ZoomDownOneStep, checkRange: true));
            ApplyMapCamera();
            ApplyMapLens();
            ShowAutomap();
            ShowFog();
            if (!GameOptions.IsOn(EnhancedFeature.FullScreenTravel)) {
                return;
            }
            float deadline = Time.unscaledTime + 1f;
            while ((_hud == null || !_hud.Applied) && Time.unscaledTime < deadline && this != null) {
                await UniTask.Yield();
            }
        }

        private void OnLoaderBuilt(System.Collections.Generic.IReadOnlyList<NavWidget> widgets) {
            _loader.Built -= OnLoaderBuilt;
            AttachContent();
        }

        // Idempotent: SetEntryState re-raises Built to rebuild the input layer, so this can be
        // reached again while the screen is already up.
        private void AttachContent() {
            VisualElement root = _document?.rootVisualElement;
            if (root == null || _worldView != null) {
                return;
            }
            // Under Enhanced full-screen the map fills the window as travel does (TASK-861), with the
            // REQ_MAP controls moved into the same HUD. A fight closes the map, so no fight check.
            _fullScreen = new FullScreenViewport(_worldViewport,
                () => GameOptions.IsOn(EnhancedFeature.FullScreenTravel), () => new Vector2(Screen.width, Screen.height));
            _worldView = new WorldViewportView(_fullScreen, _logger, forMap: true);
            _worldView.SetWorldCamera(_world?.WorldCamera);
            // Every new texture changes the camera's aspect, and the full-window lens follows it.
            _worldView.RenderTextureChanged += ApplyMapLens;
            // REQ_MAP has no viewport element of its own; the view falls back to the RE-verified
            // canonical rect, which is the same hole the travel screen's hotspot_192 sits in.
            _worldView.Attach(root);
            var town = new PartyTownName(_session, _resources, this);
            _hud = new EnhancedHudLayout(root, _session, _clock, _travelLayout.StatusFontFraction,
                EnhancedHudLayout.Map, () => town.Current);
            _hud.WaitingChanged += on => { if (_upkeep != null) _upkeep.RestPromptMuted = on; };
            VisualElement viewport = root.Q(name: "WorldViewport");
            if (viewport != null) {
                _view = new MapViewControl(_mapLayout, steps => Zoom(steps > 0
                    ? LocalMapScreen.MapAction.ZoomUpOneStep : LocalMapScreen.MapAction.ZoomDownOneStep, checkRange: true));
                _view.Attach(viewport, _world?.WorldCamera);
            }

            if (_loader.TryGetElementRect(
                    GameData.Resources.Menu.UserInterface.CompassWindowActionId, out Rect compassRect)) {
                _compass = new CompassView(_session, _resources);
                _compass.BuildAsync(CanonicalStage.GetOrCreate(root, _loader.Frame), compassRect, this).Forget();
            }

            // The active-spell plaque, drawn on the map as on travel (map_runFullMapLoop @0x6d49f -> the original's UI_DrawActiveSpellSymbols @0x6d238).
            _effectCaption = new SpellEffectCaptionView(_session, _resources, _logger);
            _effectCaption.BuildAsync(CanonicalStage.GetOrCreate(root, _loader.Frame), this).Forget();

            _partyHeads = new PartyHeadsView(_session, _resources);
            _partyHeads.Attach(root);
            _partyHeads.RenderAsync().Forget();

            AttachMarker(root);
            AttachNotes(viewport);

            // The Android pads, in the side bars as on the travel screen: the arrows still walk the
            // party here, and the driver above reads the same held pad (TASK-820).
            if (BakAgain.UI.InputCore.TouchInputState.Instance != null) {
                _touchControls = new TouchControlsView(BakAgain.UI.InputCore.TouchInputState.Instance,
                    _pointer, new GameData.Resources.Layout.TouchControlsLayout());
                _touchControls.Build(root, CanonicalStage.GetOrCreate(root, _loader.Frame));
                // Full-window, the map's buttons sit in the bars: the pads go under them, as in travel.
                _touchControls.PadBandTopOverride = () => _fullScreen != null && _fullScreen.Active
                    ? _travelLayout.TouchPadBandTop : (float?)null;
            }
            // Registered here rather than in BuildWhileHiddenAsync because the root only exists once the REQ
            // has built, and this method is the one place that is true. The guard above makes it
            // run once per show, so the callback is not stacked on a rebuild.
            root.RegisterCallback<WheelEvent>(OnWheel);
            _wheelRoot = root;
            RefreshZoomButtons(force: true);
            RefreshFollowRoadButton(force: true);
        }

        private VisualElement _wheelRoot;

        // While the town approach walk plays the map is the original's camera loop, not the player's:
        // nothing the player does reaches it (approachWalkToScenePosition @0x6dc6a reads no input).
        private bool _approaching;

        /// <summary>
        /// The approach walk to a town — <c>approachWalkToScenePosition</c> (@0x6dc6a), opened
        /// after a Yes at the gate (townTrigger_phase2 @0x7455b).
        /// </summary>
        /// <remarks>
        /// <b>The original moves the party's own camera</b>, so the walk moves the party's pose and
        /// this screen's camera, marker and compass follow it as they follow any step. One world step
        /// per <see cref="GameData.Resources.Scene.TownApproach.SecondsPerFrame"/> frame, and a frame per turn stride at a bend, at the Preferences step halved underground
        /// (approachWalkToScenePosition @0x6dc6a), glided rather than jumped. Never longer than
        /// <see cref="GameData.Resources.Scene.TownApproach.MaxSeconds"/> (TASK-1020). The caller puts the party back afterwards.
        ///
        /// <para>Opened over the travel screen it cuts in, as the original's first map frame does
        /// (approachWalkToScenePosition @0x6dc6a), and goes under the fade the location opens with. Already up, it stays up:
        /// the original then walks at the map's own zoom and returns to the map.</para>
        /// </remarks>
        public async UniTask PlayApproachAsync(System.Collections.Generic.List<(int X, int Y, ushort Heading)> path,
            IScreenNavigator navigator, IScreenFade fade) {
            bool opened = !ReferenceEquals(navigator.Current, this);
            if (opened) {
                await navigator.PushUnfaded(this);
            }
            _approaching = true;
            try {
                int step = GameData.Resources.Scene.TownApproach.StepFor(Movement?.WorldStepSpeed ?? RoadTravel.CellSize,
                    Movement?.Underground ?? false);
                int stride = Movement?.WorldTurnStride ?? 0;
                double total = GameData.Resources.Scene.TownApproach.BeatsFor(path, step, stride);
                double perBeat = GameData.Resources.Scene.TownApproach.SecondsPerBeat(total);
                float start = Time.unscaledTime;
                while (this != null) {
                    double beats = (Time.unscaledTime - start) / perBeat;
                    (int x, int y, ushort heading) = GameData.Resources.Scene.TownApproach.PoseAt(path, step, stride, beats);
                    _session.PositionX = x;
                    _session.PositionY = y;
                    _session.Rotation = unchecked((short)heading);
                    _world?.RecordFog();   // the walk moves the pose itself, so nothing else clears its fog
                    if (beats >= total) {
                        break;
                    }
                    await UniTask.Yield();
                }
                await UniTask.Yield();   // the last cell drawn before the fade takes it
            } finally {
                _approaching = false;
            }
            if (opened) {
                await (fade?.FadeOutAsync() ?? UniTask.CompletedTask);
                await navigator.PopUnfaded();
            }
        }

        /// <summary>A fight took the screen from the map; reopen it when the fight is done.</summary>
        public bool ReopenAfterFight { get; set; }
        private TouchControlsView _touchControls;

        /// <summary>
        /// Mouse wheel zooms the map, one step a notch.
        /// </summary>
        /// <remarks>
        /// <b>An addition, not a port.</b> The original binds nothing to the wheel — it is a 1993
        /// DOS game — so this exists because it is the gesture a player reaches for, and it
        /// deliberately changes nothing else: the REQ zoom buttons, PageUp/PageDown and the
        /// remembered <see cref="GameSession.MapCameraZ"/> all keep working exactly as they did.
        ///
        /// <para><b>Why the explicit Can-check rather than just calling Zoom.</b> The one-step arms
        /// do NOT clamp themselves — <see cref="LocalMapScreen.ClampsItsOwnZoom"/> is false for
        /// them precisely because they have buttons, and the button enable gate is what keeps them
        /// in range (see <see cref="RefreshZoomButtons"/>). A wheel notch has no button and so no
        /// gate, so without this it would walk the camera straight past MapMinZ/MapMaxZ. The five-
        /// step arms would self-clamp, but five steps a notch is not a zoom, it is a jump.
        ///
        /// <para>So this asks the same two predicates the gate asks, and then goes through the same
        /// <see cref="Zoom"/> the buttons use — one zoom path, one clamp rule.</para></para>
        ///
        /// <para>Wheel sign: UI Toolkit reports scrolling AWAY from the user as negative
        /// <c>delta.y</c>, which is the "zoom in" direction everywhere else, and zooming in on a
        /// top-down map means lowering the camera.</para>
        /// </remarks>
        private void OnWheel(WheelEvent evt) {
            ZoneDefinition def = _world?.ZoneDefinition;
            if (_approaching || def == null || _session == null || Mathf.Approximately(evt.delta.y, 0f)) {
                return;
            }

            if (LocalMapScreen.TryWheelZoom(evt.delta.y, _session.MapCameraZ, def.MapZoomStep,
                    def.MapMinZ, def.MapMaxZ, out LocalMapScreen.MapAction action)) {
                Zoom(action);
            }
            // Stopped either way: at the end of the range the wheel does nothing, exactly as a
            // greyed zoom button does nothing, but it is still the map's wheel.
            evt.StopPropagation();
        }

        /// <summary>
        /// Puts the party marker in the middle of the world view.
        /// </summary>
        /// <remarks>
        /// <b>The party is drawn, not implied by the camera</b> — see
        /// <see cref="OverheadMapMarker"/>. A child of the viewport element rather than a rect
        /// computed here, so it inherits the one hole the world is rendered into and cannot drift
        /// from it; the centring is the flex box's, which is the same answer as
        /// <see cref="OverheadMapMarker.TopLeftFor"/> without carrying the icon's size around.
        /// </remarks>
        private void AttachMarker(VisualElement root) {
            VisualElement viewport = root?.Q(name: "WorldViewport");
            if (viewport == null) {
                _logger.LogWarning("OverheadMapScreen: no world view, so no party marker.");

                return;
            }
            var host = new VisualElement {
                name = "BakMapMarker",
                pickingMode = PickingMode.Ignore,
                style = {
                    position = Position.Absolute,
                    left = 0, top = 0, right = 0, bottom = 0,
                    alignItems = Align.Center,
                    justifyContent = Justify.Center,
                },
            };
            _marker = new ArchiveImage { pickingMode = PickingMode.Ignore };
            host.Add(_marker);
            viewport.Add(host);
            RefreshMarker();
        }

        /// <summary>Points the marker at the party's heading, or leaves it alone if it cannot move.</summary>
        /// <remarks>
        /// Assigning the same address is a no-op inside <see cref="ArchiveImage"/>, but the icon is
        /// cached here too so a turning map never builds the string at all — this runs every frame.
        /// </remarks>
        private void RefreshMarker() {
            if (_marker == null) {
                return;
            }
            // The heading against the camera's: under north-up with no turn that is the party's own,
            // and on the turning map it is 0, the fixed arrow — the original's two cases.
            int icon = OverheadMapMarker.IconIndexFor(
                unchecked((ushort)_session.Rotation) - MapYaw(), northUp: true);
            PlaceMarker();
            if (icon == _markerIcon) {
                return;
            }
            _markerIcon = icon;
            _marker.address = $"MAPICONS.BMX#{icon}";
        }

        // The party sits wherever the camera projects it: the middle, until the view is dragged.
        private void PlaceMarker() {
            Camera cam = _world?.WorldCamera;
            VisualElement host = _marker?.parent;
            if (cam == null || host == null || _session == null) {
                return;
            }
            Vector3 v = cam.WorldToViewportPoint(
                BakCoordinateConverter.ConvertPosition(_session.PositionX, _session.PositionY, 0));
            Rect r = host.contentRect;
            _marker.style.translate = new Translate((v.x - 0.5f) * r.width, (0.5f - v.y) * r.height);
        }

        private void OnDisable() {
            _hud?.Revert();
            _hud = null;
            if (_loader != null) _loader.DimGatedFaces = false;
            _view?.Detach();
            _view = null;
            _shownHeight = -1f;
            if (_loader != null) {
                _loader.Built -= OnLoaderBuilt;
            }
            if (_wheelRoot != null) {
                _wheelRoot.UnregisterCallback<WheelEvent>(OnWheel);
                _wheelRoot = null;
            }
            _worldView?.Dispose();
            _worldView = null;
            _partyHeads?.Dispose();
            _partyHeads = null;
            _compass = null;
            _effectCaption?.Dispose();
            _effectCaption = null;
            // The marker goes with the viewport element it hangs off; drop the handle so a re-show
            // rebuilds it rather than pointing at a detached element.
            _marker = null;
            _markerIcon = -1;
            _movementDriver = null;
            _touchControls?.Dispose();
            _touchControls = null;
            // Put the sky, the horizon, the fog and the far plane back before the camera, so the
            // travel view is whole the moment it is shown again.
            _world?.Environment?.SetOverheadMapMode(
                _world.WorldCamera, on: false, cameraHeight: 0f,
                mapViewHeight: _worldViewport.CanonicalRect.Height,
                focalLength: _world?.ZoneDefinition?.FocalLength ?? _worldViewport.FocalLength);
            // ...and put the world's own entities back if this was a dungeon automap.
            _world?.Automap?.Hide();
            _fog?.Dispose();
            _fog = null;
            _noteEditing?.Cancel();
            _noteEditing = null;
            _notePins?.Detach();
            _notePins = null;
            // Hand the camera back. SyncToCamera re-derives height, pitch and heading from the
            // session, so nothing needs saving on the way in — and leaving it looking down would
            // return the player to a world view pointed at the ground.
            Movement?.SyncToCamera();
        }

        private ICheatInput _cheat;
        private BakAgain.UI.Cheats.ChestCheatScreen _cheatChest;
        private float _cheatHeldSince = -1f;

        /// <summary>
        /// RShift+Alt+` HELD opens CHEAT CENTRAL's cipher chest (map_runFullMapLoop @0x6d49f). The modifiers are
        /// tested at the press; letting go of ` before the hold is up cancels it.
        /// </summary>
        private void OpenCheatChestOnALongHold(bool ownsInput) {
            if (!ownsInput || _cheat == null || _cheatChest == null) {
                _cheatHeldSince = -1f;
                return;
            }
            if (_cheat.CheatKeyPressed && _cheat.CheatChordHeld) {
                _cheatHeldSince = Time.unscaledTime;
            }
            if (_cheatHeldSince < 0f) {
                return;
            }
            if (!_cheat.CheatKeyHeld) {
                _cheatHeldSince = -1f;
                return;
            }
            if (Time.unscaledTime - _cheatHeldSince < GameData.Resources.World.CheatCentral.ChestHoldSeconds) {
                return;
            }
            _cheatHeldSince = -1f;
            _cheatChest.OpenWithCipherAsync().Forget();
        }

        private bool _closingForWorldExit;
        private Core.Services.PartyUpkeepService _upkeep;
        private GameData.Resources.Location.PendingTeleport _teleport;

        /// <summary>
        /// A world-loop exit request ends the map, checked every pass as the map loop does
        /// (map_runFullMapLoop @0x6d49f) — the cheat chest's chapter skip raises one under this screen.
        /// </summary>
        private void CloseOnAWorldExitRequest(bool ownsInput) {
            if (!ownsInput || _closingForWorldExit || _session == null || _session.ChapterTransitionPending == 0) {
                return;
            }
            _closingForWorldExit = true;
            _navigator?.Pop().Forget();
        }

        /// <summary>
        /// A fight that starts while the map is up — the party walked into an encounter on it —
        /// takes the screen. The original runs the fight full-screen from inside the map loop
        /// (combTrigger_phase2 via dispatchTriggers_phase2, the original's map_runFullMapLoop @0x6d49f); here the
        /// map closed nothing and the fight played out unseen beneath it. The original's loop then
        /// carries on with the map, so <see cref="ReopenAfterFight"/> asks the travel HUD to bring it
        /// back once the fight is over.
        /// </summary>
        private void CloseWhenAFightStarts() {
            if (_closingForWorldExit || _world == null || !_world.FightInProgress) {
                return;
            }
            _closingForWorldExit = true;
            ReopenAfterFight = true;
            _navigator?.Pop().Forget();
        }

        /// <summary>
        /// A step onto a pit, or the party going down, ends the map: the original's map loop drops
        /// the party and sets global_30016_combatExitRequest, which stops it (worldCross_pitDescent @0x79ae0, the original's map_runFullMapLoop @0x6d49f),
        /// and a party down closes it before dialog 0x145 (map_runFullMapLoop @0x6d49f). The travel HUD's own pass runs
        /// the fall and the party-down exit once the map is gone; here the pending crossing waited
        /// for the map to close and the next step overwrote it, so a pit walked on the map never
        /// fired (TASK-1229). Only while the map is the top screen: the navigator pops the TOP, so with the
        /// camp or the inventory raised over the map that pop took them instead, and the map stayed up with
        /// walking off. Once they close, the map is on top and closes then.
        /// </summary>
        private void CloseWhenTheWorldLoopEnds(bool onTop) {
            if (!onTop || _closingForWorldExit || !WorldLoopEnds()) {
                return;
            }
            _closingForWorldExit = true;
            _navigator?.Pop().Forget();
        }

        // A queued move or a ground pile also takes the map down, so the travel HUD's pass runs it at
        // once. The original handles both inside the map loop and stays on the map (map_runFullMapLoop @0x6d49f);
        // closing it is ours, and better than the old wait for the player to close it
        // (TASK-1229 D4/D5).
        private bool WorldLoopEnds() =>
            (Movement?.DescentPending ?? false)
            || (_teleport?.HasAnything ?? false)
            || (_session?.GroundPile?.Items is { Count: > 0 })
            || (_session != null && GameData.Resources.GameState.PartyDownState.EndsTheLoop(_session.PartyDeathState));

        private void Update() {
            if (_worldView == null) {
                return;
            }
            // Same gate the travel HUD uses: a dialog over the map is resolved above this screen's
            // layer, so the party stops while it is up.
            bool onTop = _layerHost != null && _layerHost.IsInputActive;
            bool ownsInput = !_approaching && onTop;
            _touchControls?.Refresh(inFight: false);
            // The map loop keeps the world's light on the clock as travel does.
            _world?.Lighting?.Refresh();
            _movementDriver?.Tick(ownsInput && !WorldLoopEnds());
            ToggleNorthUpIfAsked(ownsInput);
            // The HUD is shown while the walk plays: the original walks inside the travel chrome.
            _hud?.Sync(_fullScreen != null && _fullScreen.Active, onTop);
            _effectCaption?.Refresh();
            if (_hud != null) {
                _effectCaption?.SetVisible(!_hud.Applied || _hud.Shown, onlyWithRunes: _hud.Applied);
                if (_loader != null) _loader.DimGatedFaces = _hud.Applied;   // TASK-1257
            }
            OpenCheatChestOnALongHold(ownsInput);
            CloseOnAWorldExitRequest(ownsInput);
            CloseWhenAFightStarts();
            CloseWhenTheWorldLoopEnds(onTop);
            // The hour's "too tired" line plays on the map: the original's map loop advances the
            // clock itself (map_runFullMapLoop @0x6d49f) and its hourly upkeep shows 0x40 there (gstate_hourly_tick @0x4291e).
            if (!_closingForWorldExit) {
                InGameScreen.TellQueuedAfflictions(_upkeep, _session, _dialogs, destroyCancellationToken);
            }
            // After the driver, because a step re-syncs the camera to the travel pose.
            ApplyMapCamera();
            _fog?.Refresh(_session.Enhanced.Fog, _session.CurrentZone, _session.PositionX, _session.PositionY);
            if (_notePins != null && _world?.WorldCamera != null) {
                _notePins.Sync(_session.Enhanced.Notes, _session.CurrentZone, _world.WorldCamera);
            }
            RefreshMarker();
            _compass?.Refresh();
            RefreshFollowRoadButton(force: false);
            _worldView.Tick();
            RefreshZoomButtons(force: false);
        }

        /// <summary>
        /// 'N' — hold north at the top, or let the map turn with the party.
        /// </summary>
        /// <remarks>
        /// Keyboard only: the original gives it no REQ_MAP button and no help record, and it is in
        /// the CD build alone. The backdrop is left as it is — the option changes what the camera
        /// points at, not what map mode means.
        ///
        /// <para>Gated on the same flag as the movement driver, and for the same reason: the
        /// original reads this key from the map's own input loop, which is not running while a
        /// dialog sits above the map. Ungated, a key pressed at a dialog would turn the map under
        /// it.</para>
        /// </remarks>
        private void ToggleNorthUpIfAsked(bool ownsInput) {
            if (!ownsInput || _mapOptions == null || !_mapOptions.ToggleNorthUpMap) {
                return;
            }
            GameOptions.NorthUpMap = !GameOptions.NorthUpMap;
            _view?.Recentre();
        }

        /// <summary>
        /// Puts the map pose on the world camera: the party's position, the remembered height, and
        /// the straight-down pitch.
        /// </summary>
        /// <remarks>
        /// Re-applied every frame rather than once on show, because every step and turn runs
        /// <see cref="PartyMovement.SyncToCamera"/>, which writes the travel height and pitch back.
        /// The yaw is the party's, unless north-up is on — see
        /// <see cref="LocalMapScreen.MapRendersWithYaw"/>, which is the other half of the same
        /// decision <see cref="RefreshMarker"/> makes about the icon.
        /// </remarks>
        private void ApplyMapCamera() {
            Camera cam = _world?.WorldCamera;
            if (cam == null || _session == null) {
                return;
            }
            ClampZoomIntoRange();
            // A step or a turn of the party puts a dragged or turned view back on it.
            var pose = (_session.PositionX, _session.PositionY, _session.Rotation);
            if (_shownHeight >= 0f && pose != _partyPose) {
                _view?.Recentre();
            }
            _partyPose = pose;

            // The shown height eases to the zoom step; the step itself is what the session keeps.
            float target = _session.MapCameraZ / BakCoordinateConverter.WorldScale;
            float before = _shownHeight;
            _shownHeight = _shownHeight < 0f ? target
                : Mathf.Lerp(_shownHeight, target, 1f - Mathf.Exp(-_mapLayout.ZoomEaseRate * Time.unscaledDeltaTime));
            if (Mathf.Abs(_shownHeight - target) < 0.01f) {
                _shownHeight = target;
            }
            if (before >= 0f && !Mathf.Approximately(before, target)) {
                // A zoom is about the party: a dragged view slides home as the height eases, and
                // is on the party when the step is reached.
                _view?.PullIn((_shownHeight - target) / (before - target));
            }

            cam.transform.rotation = BakCoordinateConverter.ConvertRotation(
                unchecked((ushort)LocalMapScreen.TopDownPitch), 0, unchecked((ushort)MapYaw()));
            _view?.Clamp(_shownHeight);
            Vector3 party = BakCoordinateConverter.ConvertPosition(_session.PositionX, _session.PositionY, 0);
            Vector2 pan = _view?.Pan ?? Vector2.zero;
            cam.transform.position = new Vector3(party.x + pan.x, _shownHeight, party.z + pan.y);
            if (before >= 0f && !Mathf.Approximately(before, _shownHeight)) {
                // The fog and far plane are keyed to the height, so an easing zoom moves them too.
                ApplyMapLens();
            }
        }

        // The party's yaw unless north-up (LocalMapScreen.MapRendersWithYaw), plus any turn the
        // player has given the view.
        private int MapYaw() =>
            (LocalMapScreen.MapRendersWithYaw(unchecked((ushort)_session.Rotation), NorthUp) + (_view?.Turn ?? 0)) & 0xFFFF;

        /// <summary>
        /// Puts the world's backdrop into map mode at the current height.
        /// </summary>
        /// <remarks>
        /// Applied on show and on every zoom rather than per frame: it writes global render settings,
        /// and only the height it is keyed to ever changes. <see cref="ZoneEnvironment"/> owns what
        /// map mode actually means.
        /// </remarks>
        private void ApplyMapLens() {
            Camera cam = _world?.WorldCamera;
            if (cam == null) {
                return;
            }

            // The map reuses the travel viewport, so its rect — and therefore its FOV — is that one's.
            int focal = _world?.ZoneDefinition?.FocalLength ?? _worldViewport.FocalLength;
            _world.Environment?.SetOverheadMapMode(
                cam, on: true, cameraHeight: cam.transform.position.y,
                mapViewHeight: _worldViewport.CanonicalRect.Height, focalLength: focal);
            if (_fullScreen != null && _fullScreen.Active && cam.aspect > 0f) {
                // Full-window, the lens widens until the faithful view is covered, as travel's does.
                cam.fieldOfView = (float)GameData.Resources.World.WorldProjection.CoverVerticalFovDegrees(
                    _worldViewport.CanonicalRect.Width,
                    _worldViewport.CanonicalRect.Height / GameData.Resources.World.WorldProjection.MapStretch, focal, cam.aspect);
            }
        }

        private BakAgain.World.Rendering.MapFogOverlay _fog;
        private MapNotes.MapNotePins _notePins;
        private System.Threading.CancellationTokenSource _noteEditing;

        // Map notes, Enhanced only (TASK-873): pins for this zone's notes, and a right-click or a still
        // long-press on the map opens the editor for a new one there.
        private void AttachNotes(VisualElement viewport) {
            if (viewport == null || _view == null || !GameOptions.Enhanced || _session == null) {
                return;
            }
            _notePins = new MapNotes.MapNotePins(viewport, _mapLayout, note => EditNoteAsync(viewport, note, existing: true).Forget());
            _view.PressedInPlace = pos => {
                if (TryGroundUnder(viewport, pos, out int x, out int y)) {
                    var note = new GameData.Resources.GameState.MapNote { Zone = _session.CurrentZone, X = x, Y = y };
                    EditNoteAsync(viewport, note, existing: false).Forget();
                }
            };
        }

        // The ground the camera shows under a panel point, on the zone's base plane.
        private bool TryGroundUnder(VisualElement viewport, Vector2 panel, out int x, out int y) {
            x = y = 0;
            Camera cam = _world?.WorldCamera;
            Rect r = viewport.worldBound;
            if (cam == null || r.width <= 0f || r.height <= 0f) {
                return false;
            }
            Ray ray = cam.ViewportPointToRay(new Vector3((panel.x - r.x) / r.width, 1f - (panel.y - r.y) / r.height, 0f));
            if (!new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float t)) {
                return false;
            }
            Vector3 hit = ray.GetPoint(t);
            x = Mathf.RoundToInt(hit.x * BakCoordinateConverter.WorldScale);
            y = Mathf.RoundToInt(hit.z * BakCoordinateConverter.WorldScale);
            return true;
        }

        private async UniTaskVoid EditNoteAsync(VisualElement viewport, GameData.Resources.GameState.MapNote note, bool existing) {
            if (_noteEditing != null) {
                return;
            }
            // Its own source, disposed here: a hide nulls the field, and a new editor may own it by the
            // time this one's cancellation resumes.
            var editing = new System.Threading.CancellationTokenSource();
            _noteEditing = editing;
            try {
                MapNotes.MapNoteEdit outcome = await MapNotes.MapNoteEditor.ShowAsync(
                    viewport, BakAgain.UI.InputCore.UiDriver.Stack, note, existing, _mapLayout, editing.Token);
                var notes = _session.Enhanced.Notes;
                if (outcome == MapNotes.MapNoteEdit.Saved && !existing) {
                    notes.Add(note);
                } else if (outcome == MapNotes.MapNoteEdit.Deleted) {
                    notes.Remove(note);
                }
                _notePins?.Invalidate();
                _logger?.LogInformation("Map note {Outcome} in zone {Zone} at ({X},{Y}); {Count} notes.",
                    outcome, note.Zone, note.X, note.Y, notes.Count);
            } finally {
                editing.Dispose();
                if (ReferenceEquals(_noteEditing, editing)) {
                    _noteEditing = null;
                }
            }
        }

        // Above ground in Enhanced, a game that tracks its fog shows only what the party has been near
        // (TASK-873). Underground has the automap instead; an untracked save is shown whole.
        private void ShowFog() {
            if (_fog != null || _world?.Automap != null || _world?.Environment == null
                || !GameOptions.IsOn(EnhancedFeature.FogOfWar)
                || _session?.Enhanced.Fog.Tracked != true) {
                return;
            }
            _fog = new BakAgain.World.Rendering.MapFogOverlay(_world.Environment.MapFillColor);
            _fog.Refresh(_session.Enhanced.Fog, _session.CurrentZone, _session.PositionX, _session.PositionY);
        }

        // Underground, the map is not the world seen from above — it is the dungeon automap: the
        // same placements drawn from the map model table, of which only the ones the party has
        // walked past appear. Above ground Automap is null and this does nothing.
        private void ShowAutomap() {
            DungeonAutomapView automap = _world?.Automap;
            if (automap != null) {
                int shown = automap.Show(_session?.AutomapVisits, _session?.CurrentZone ?? 0);
                _logger?.LogInformation("Dungeon automap: showing {Shown} of {Mapped} mapped placements.",
                    shown, automap.PlacementCount);
            }
        }

        // The height is seeded per zone by WorldRuntime; this only catches a session that never got
        // a seed (a world built before this screen existed, or a test), so the first open still
        // frames something instead of sitting at ground level.
        private void ClampZoomIntoRange() {
            ZoneDefinition def = _world?.ZoneDefinition;
            if (def == null) {
                return;
            }
            if (_session.MapCameraZ < def.MapMinZ) {
                _session.MapCameraZ = def.MapMinZ;
            } else if (_session.MapCameraZ > def.MapMaxZ) {
                _session.MapCameraZ = def.MapMaxZ;
            }
        }

        /// <param name="checkRange">For a gesture: the one-step arms clamp nothing themselves, so a
        /// control without a gated button asks the same predicates the gate does (see <see cref="OnWheel"/>).</param>
        private void Zoom(LocalMapScreen.MapAction action, bool checkRange = false) {
            ZoneDefinition def = _world?.ZoneDefinition;
            if (def == null || _session == null) {
                return;
            }
            if (checkRange && !(action == LocalMapScreen.MapAction.ZoomUpOneStep
                    ? LocalMapScreen.CanZoomUp(_session.MapCameraZ, def.MapZoomStep, def.MapMaxZ)
                    : LocalMapScreen.CanZoomDown(_session.MapCameraZ, def.MapZoomStep, def.MapMinZ))) {
                return;
            }
            long from = _session.MapCameraZ;
            _session.MapCameraZ = LocalMapScreen.CameraZAfter(
                action, from, def.MapZoomStep, def.MapMinZ, def.MapMaxZ);
            RefreshZoomButtons(force: false);
        }

        /// <summary>
        /// Greys out a zoom button when a whole step no longer fits.
        /// </summary>
        /// <remarks>
        /// <b>This is what keeps the one-step zooms in range at all</b> — they clamp nothing
        /// themselves (<see cref="LocalMapScreen.ClampsItsOwnZoom"/>), so the gate is the guard.
        /// Re-evaluated every frame like the original's loop, but written only on a change:
        /// SetEntryState re-raises Built, and rebuilding the REQ every frame would be a stutter.
        /// </remarks>
        private void RefreshZoomButtons(bool force) {
            ZoneDefinition def = _world?.ZoneDefinition;
            if (def == null || _loader == null || !_loader.IsBuilt) {
                return;
            }
            bool up = LocalMapScreen.CanZoomUp(_session.MapCameraZ, def.MapZoomStep, def.MapMaxZ);
            bool down = LocalMapScreen.CanZoomDown(_session.MapCameraZ, def.MapZoomStep, def.MapMinZ);
            if (!force && up == _zoomUpLive && down == _zoomDownLive) {
                return;
            }
            _zoomUpLive = up;
            _zoomDownLive = down;
            _loader.SetEntryState(ZoomUpActionId, visible: true, navigable: up);
            _loader.SetEntryState(ZoomDownActionId, visible: true, navigable: down);
            // The original's gate is a picture too: a zoom that no longer fits is drawn as the bare
            // stone (map_runFullMapLoop @0x6d49f sets disabled). Without this the map opened at its top
            // height still showed the zoom-out icon, under camp as well (TASK-791).
            _loader.SetEntryGate(ZoomUpActionId, !up);
            _loader.SetEntryGate(ZoomDownActionId, !down);
        }

        /// <summary>
        /// Greys out follow-road off the road, as on the travel HUD: updateMovementButtonGate
        /// (updateMovementButtonGate @0x6c97b) gates REQ_MAIN's entry and REQ_MAP's together, and lights both while travelling.
        /// </summary>
        private void RefreshFollowRoadButton(bool force) {
            if (Movement == null || _loader == null || !_loader.IsBuilt) {
                return;
            }
            bool on = Movement.IsTravelling, usable = on || Movement.StandsOnRoad();
            if (!force && usable == _followRoadUsable && on == _followRoadOn) {
                return;
            }
            _followRoadUsable = usable;
            _followRoadOn = on;
            _loader.SetEntryState(FollowRoadActionId, visible: true, navigable: usable);
            _loader.SetEntryGate(FollowRoadActionId, !usable);
        }

        private bool _followRoadUsable, _followRoadOn;

        private const int FollowRoadActionId = 19;
        private const int ZoomUpActionId = 0x49;
        private const int ZoomDownActionId = 0x51;

        public void PrimaryAction(int menuEntryActionId) {
            if (_approaching) {
                return;
            }
            if (IsPortrait(menuEntryActionId)) {
                // With Shift held, the character sheet (map_runFullMapLoop @0x6d49f); else the inventory.
                int slot = menuEntryActionId - ActionPartyMember1;
                if (BakAgain.UI.InputCore.InputDriver.ShiftHeld) {
                    if (slot < _session.ActivePartyIndices.Length) {
                        _characterSheet?.RunAsync(slot).Forget();
                    }
                } else if (_inventoryMenu != null && _inventoryMenu.SetMember(slot)) {
                    _navigator.Push(_inventoryMenu).Forget();
                }
                return;
            }

            LocalMapScreen.MapAction action = LocalMapScreen.ActionFor(menuEntryActionId);
            switch (action) {
                case LocalMapScreen.MapAction.MoveForward: Movement?.MoveForward(); break;
                case LocalMapScreen.MapAction.MoveBackward: Movement?.MoveBackward(); break;
                case LocalMapScreen.MapAction.TurnLeft: Movement?.TurnLeft(); break;
                case LocalMapScreen.MapAction.TurnRight: Movement?.TurnRight(); break;
                case LocalMapScreen.MapAction.ZoomUpOneStep:
                case LocalMapScreen.MapAction.ZoomDownOneStep:
                case LocalMapScreen.MapAction.ZoomUpFiveSteps:
                case LocalMapScreen.MapAction.ZoomDownFiveSteps:
                    Zoom(action);
                    break;
                case LocalMapScreen.MapAction.ToggleFollowRoad: ToggleFollowRoad(); break;
                case LocalMapScreen.MapAction.ShowFullMap: ShowFullMap(); break;
                // Opened directly, not pushed: the camp panel covers the viewport and leaves the
                // chrome around it, the same way it does over the travel HUD.
                // The map's Encamp is UI_Encamp too (map_runFullMapLoop @0x6d49f), so it is refused with 0x65 when
                // a hostile is in view, as the HUD's is (UI_Encamp @0x703d0; TASK-1108).
                case LocalMapScreen.MapAction.Encamp:
                    if (_world?.CampIsWatched() == true) {
                        _dialogs?.ShowById((int)GameData.Resources.World.CampRefusal.WatchedDialogId).Forget();
                    } else {
                        _campMenu?.Open();
                    }
                    break;
                case LocalMapScreen.MapAction.Close: _navigator?.Pop().Forget(); break;
                default:
                    _logger.LogDebug("OverheadMapScreen unhandled primary action {ActionId}.",
                        menuEntryActionId);
                    break;
            }
        }

        public async Awaitable SecondaryAction(int menuEntryActionId) {
            if (_approaching) {
                return;
            }
            // Right-click / Shift on a portrait opens the character sheet where a plain click opens
            // the inventory — the travel HUD's idiom, on the same three click areas.
            if (IsPortrait(menuEntryActionId) && _characterSheet != null) {
                await _characterSheet.RunAsync(menuEntryActionId - ActionPartyMember1).AsTask();

                return;
            }

            int helpId = LocalMapScreen.DescribeDialogFor(LocalMapScreen.ActionFor(menuEntryActionId));
            if (helpId == 0 || _dialogs == null) {
                return;
            }
            await _dialogs.ShowById(helpId).AsTask();
        }

        private static bool IsPortrait(int actionId) =>
            actionId >= ActionPartyMember1 && actionId <= ActionPartyMember1 + 2;

        private void ToggleFollowRoad() {
            if (Movement == null) {
                return;
            }
            if (Movement.IsTravelling) {
                Movement.DisengageTravel();
            } else {
                Movement.TryEngageTravel();
            }
        }

        private void ShowFullMap() => OpenFullMapAsync(_fullMap, _session, _resources, _navigator, this).Forget();

        // Every zone's notes where the full map shows their tile (FullMapPositions.MarkerFor); a note on a
        // tile the full map has no spot for is left off, as the party marker is.
        private static async UniTask<System.Collections.Generic.List<FullMapView.NotePin>> FullMapNotesAsync(
                GameSession session, IResourceProviderService resources, object owner) {
            var pins = new System.Collections.Generic.List<FullMapView.NotePin>();
            var positions = await resources.LoadAssetAsync<GameData.Resources.Location.FullMapPositions>("FMAP_XY.DAT", owner);
            if (positions == null) {
                return pins;
            }
            var refs = new System.Collections.Generic.Dictionary<int, ZoneRef>();
            foreach (GameData.Resources.GameState.MapNote note in session.Enhanced.Notes) {
                if (!refs.TryGetValue(note.Zone, out ZoneRef zoneRef)) {
                    zoneRef = note.Zone >= 1 && note.Zone <= 12
                        ? await resources.LoadAssetAsync<ZoneRef>($"Z{note.Zone:D2}REF.DAT", owner) : null;
                    refs[note.Zone] = zoneRef;
                }
                if (zoneRef == null) {
                    continue;
                }
                var m = positions.MarkerFor(note.Zone, zoneRef, note.X, note.Y, 0);
                if (m.Visible) {
                    pins.Add(new FullMapView.NotePin(m.XPercent, m.YPercent, note.Icon, note.Text));
                }
            }
            return pins;
        }

        /// <summary>
        /// The player's full map — from the local map's button or F there, and F on the travel HUD
        /// (UI_full_map from the original's map_runFullMapLoop @0x6d49f and the original's MainGameLoop @0x6c1da).
        /// </summary>
        internal static async UniTaskVoid OpenFullMapAsync(FullMapView fullMap, GameSession session,
                IResourceProviderService resources, IScreenNavigator navigator, object owner) {
            if (fullMap == null) {
                return;
            }
            await session.PlaceMapMarkerAsync(resources, owner);
            fullMap.SetMarker(session.MapMarkerVisible, session.MapMarkerXPercent,
                session.MapMarkerYPercent, session.MapMarkerIcon);
            if (GameOptions.Enhanced && session.Enhanced.Notes.Count > 0) {
                fullMap.SetNotes(await FullMapNotesAsync(session, resources, owner));
            }
            // The player opened this one, so it needs REQ_FMAP's Exit widget. The loading-screen
            // caller passes null instead and is dismissed by the flow behind it; without this the
            // map was a dead end, closable by nothing at all.
            fullMap.SetExitAffordance(() => navigator.Pop().Forget());
            navigator.Push(fullMap).Forget();
        }

        // --- IMenuStateProvider ---

        /// <summary>Reads the movement, not a local flag — travel ends for reasons the player did
        /// not ask for, so a click-toggled flag would go stale (same as the travel HUD).</summary>
        public bool GetToggleState(int actionId) =>
            LocalMapScreen.ActionFor(actionId) == LocalMapScreen.MapAction.ToggleFollowRoad
            && Movement != null && Movement.IsTravelling;

        // --- IScreenInput (REQ_MAP is an InteractiveScreen: the screen owns arrows and Enter) ---

        public bool WantsText => false;

        /// <summary>
        /// The coarse directions are the zoom; the arrows are deliberately NOT handled here.
        /// </summary>
        /// <remarks>
        /// A held arrow already reaches <see cref="ClassicMovementDriver"/> through the gameplay
        /// axis, which is what gives the original's held-key repeat. Stepping here as well would
        /// move the party twice for one press.
        /// </remarks>
        public bool OnDirection(NavDirection dir, bool ctrl) {
            if (_approaching) {
                return true;
            }
            switch (dir) {
                case NavDirection.PageUp: Zoom(LocalMapScreen.MapAction.ZoomUpOneStep); return true;
                case NavDirection.PageDown: Zoom(LocalMapScreen.MapAction.ZoomDownOneStep); return true;
                // Home/End — the five-step jumps, which have no button of their own.
                case NavDirection.First: Zoom(LocalMapScreen.MapAction.ZoomUpFiveSteps); return true;
                case NavDirection.Last: Zoom(LocalMapScreen.MapAction.ZoomDownFiveSteps); return true;
                default: return false;
            }
        }

        public bool OnTab(bool shift) => false;

        /// <summary>
        /// A letter on the map screen — which is how the map CLOSES on the same key that opened it.
        /// </summary>
        /// <remarks>
        /// <b>One action does both halves in the original.</b> The travel loop sends action 0x32 to
        /// <c>map_runFullMapLoop()</c> (MainGameLoop @0x6c1da) and the map screen's own dispatch for 0x32 sets
        /// <c>keep_running = 0</c> (map_runFullMapLoop @0x6d49f) — and 0x32 is simply M's DOS scancode, which is why
        /// no key table exists on either side. <see cref="LocalMapScreen.ActionFor"/> already maps
        /// 0x32 to Close; nothing was ever delivering it from a key (TASK-584).
        ///
        /// <para>Routed through <see cref="PrimaryAction"/> rather than popping directly, so a
        /// letter reaches exactly the handler its button would and the screen keeps one dispatch.</para>
        /// </remarks>
        public void OnText(char c) {
            if (_approaching) {
                return;
            }
            int action = GameData.Resources.World.TravelHotkeys.ActionFor(c);
            if (action != GameData.Resources.World.TravelHotkeys.NoAction) {
                PrimaryAction(action);
            }
        }

        public bool OnEdit(EditKey key) => false;

        public void OnSubmit() { }

        public void OnCancel() {
            if (!_approaching) {
                _navigator?.Pop().Forget();
            }
        }
    }
}
