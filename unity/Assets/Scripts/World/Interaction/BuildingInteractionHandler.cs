namespace BakAgain.World.Interaction {
    using BakAgain.Core;
    using BakAgain.UI;
    using BakAgain.UI.Inventory;
    using BakAgain.World.Converters;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Data;
    using GameData.Resources.World;

    /// <summary>
    /// Clicking a building or town gate — <c>handle_Building</c> (@0x76b39).
    /// </summary>
    /// <remarks>
    /// <b>A building is a way IN, not a container.</b> The rules are
    /// <see cref="FixedObjectClick"/>; this resolves the placement record into that decision's
    /// arguments and acts on the answer.
    ///
    /// <para>Everything it needs is on the one record: the interact message and its flag bits in
    /// the dialog block, the lookup key in the lock block, and the GDS scene it leads to — plus
    /// whether it has a hotspot at all — in the encounter block, which IS the original's
    /// <c>dataType_Encounter</c>.</para>
    /// </remarks>
    public sealed class BuildingInteractionHandler : IWorldInteractionHandler {
        private readonly GameSession _session;
        private readonly IDialogManager _dialog;
        private readonly InventoryMenu _inventoryMenu;
        private readonly UI.Navigation.IScreenNavigator _navigator;
        private readonly Scenes.LocationScenePlayer _locations;

        public BuildingInteractionHandler(GameSession session, IDialogManager dialog,
            InventoryMenu inventoryMenu, UI.Navigation.IScreenNavigator navigator,
            Scenes.LocationScenePlayer locations = null,
            System.Func<int, int, Hotspots.HotspotService.TrapDispatch> fireTrap = null) {
            _session = session;
            _dialog = dialog;
            _inventoryMenu = inventoryMenu;
            _navigator = navigator;
            _locations = locations;
            _fireTrap = fireTrap;
        }

        // Springs a trapped location's ambush. Optional and resolved lazily by the caller for the
        // same reason PitInteractionHandler's movement seam is: the fight lives on WorldRuntime,
        // which is built at a different moment from this list.
        private readonly System.Func<int, int, Hotspots.HotspotService.TrapDispatch> _fireTrap;

        public string Behavior => "building";

        public async UniTask HandleAsync(WorldEntity entity, bool isPrimary) {
            (int bakX, int bakY) = BakCoordinateConverter.ToBakXY(entity.transform.position);
            SaveGameContainerData placement =
                _session.GetContainerAt(_session.CurrentZone, bakX, bakY);

            SaveGameContainerEncounterData hotspot = placement?.EncounterData;

            // *** THE REACH TEST IS A TILE COMPARISON AND IT COMES FIRST — BEFORE THE SOUND. ***
            // A TRAPPED object clicked from the next tile along produces nothing at all, which is
            // the original's behaviour and not an oversight to improve on.
            //
            // *** AND "TRAPPED" IS THE FLAG, NOT THE RECORD. *** This passed `hotspot != null`,
            // which pinned every encounter-bearing object to the party's own tile — 28 of the 96
            // that carry encounter data fire no trap and should be clickable from anywhere.
            // The original's handle_Building @0x76b39 tests the subrecord AND the byte inside it.
            if (!FixedObjectClick.IsWithinReach(hotspot?.HasHotspotSet ?? false,
                    WorldPlacement.TileOf(bakX), WorldPlacement.TileOf(bakY),
                    WorldPlacement.TileOf(_session.PositionX),
                    WorldPlacement.TileOf(_session.PositionY))) {
                return;
            }

            Audio.MenuSoundService.Instance?.Play(FixedObjectClick.ClickSound);

            // *** A SECONDARY CLICK DESCRIBES; IT DOES NOT ENTER. *** The original's gate is
            // menu_getButtonClicked() != 1 — the poll's "which button", not a mode (see
            // MenuClickButton). It publishes the object's kind for the message to name and answers
            // with one dialog, so right-clicking a gate tells you what it is and leaves you outside.
            if (!isPrimary) {
                _session.SetGlobalValue(GdsDialogArgument,
                    placement?.DialogData?.ExamineMessageIndex ?? 0);
                await _dialog.ShowById(FixedObjectClick.DescribeDialog);

                return;
            }

            long dialogId = FixedObjectAccess.InteractDialogId(placement) ?? 0;
            int flags = placement?.DialogData?.Flags ?? 0;
            // A global the save has never written reads as absent; the gate treats that as "not
            // set", which is what an untouched story flag means.
            int eventValue = _session.GetGlobalValue(FixedObjectClick.EntryEventKey) ?? 0;

            // Published before the message plays, so a gated door can say something different
            // while it is still shut.
            _session.SetGlobalValue(GdsDialogArgument,
                FixedObjectClick.GateArgument(flags, eventValue));

            FixedObjectClick.Outcome outcome = FixedObjectClick.Resolve(
                FixedObjectAccess.LockValue(placement), dialogId != 0,
                hotspot != null && hotspot.GdsNumber != 0, flags, eventValue);

            // *** THE MESSAGE COMES AFTER THE HOTSPOT, AND A SPRUNG AMBUSH SKIPS IT. ***
            // The original's handle_Building @0x76b39: only a record carrying MessageFirstFlag speaks before the hotspot
            // dispatch (and none shipped does); every other message plays after it, and only when
            // the dispatch let the click go on. Playing it first had the Crystal Grove's dwellings say
            // "finally assured that they were alone, went inside" and then spring their ambush —
            // the original opens straight on "The door burst open".
            bool speaks = dialogId != 0 && outcome != FixedObjectClick.Outcome.NothingToDo;
            if (speaks && (flags & FixedObjectClick.MessageFirstFlag) != 0) {
                // The early message's refusal drops the hotspot and ends the click.
                if (FixedObjectClick.AnswerCancelsClick(await _dialog.ShowById((int)dialogId))) {
                    return;
                }
                speaks = false;
            }

            // *** A TRAPPED LOCATION SPRINGS ITS AMBUSH HERE — BEFORE THE GDS/LOCK/INVENTORY ARM. ***
            // handle_Building @0x76c76: encounter data present, hasHotspot non-zero, then
            // sub_stub187_34(def_trap_dat, encounter.x, encounter.y). Putting it after the branch
            // would let a town scene open on top of the fight.
            //
            // *** THE SUB-TILE COMES FROM THE ENCOUNTER RECORD, NOT THE OBJECT. *** Passing the
            // clicked entity's own coordinates looks right and fires the wrong trap, or none.
            if (hotspot != null && hotspot.HasHotspotSet && _fireTrap != null) {
                // hotspot_dispatchTypeAtPoint (handle_Building @0x76b39): no trap hotspot at the point says
                // 154 and stops; a trap that fired, or an armed ambush even when spotted, stops without going on.
                Hotspots.HotspotService.TrapDispatch trap = _fireTrap(hotspot.HotspotX, hotspot.HotspotY);
                if (trap == Hotspots.HotspotService.TrapDispatch.NoTrap) {
                    await _dialog.ShowById(FixedObjectClick.NothingToDoDialog);
                    return;
                }
                if (trap == Hotspots.HotspotService.TrapDispatch.Blocks) {
                    return;
                }
            }

            // *** A LOCKED BUILDING RUNS ITS LOCK FIRST. *** The original's handle_Building @0x76b39: `if (lookupkey != 0)
            // { if (picklock_openScreenWithBestPicker(lookupkey, 2, 0) == 0) goto cleanup; }`, before the message.
            // Skipping it let Stellan's house (lock 103, Nivek's key only) open in any chapter, and
            // the spy note chapter 6 needs could be taken and lost long before then (forum p169).
            int lockKey = FixedObjectAccess.LockValue(placement);
            if (lockKey != 0 && !await LockOpensAsync(lockKey)) {
                return;
            }

            // *** A NEGATIVE ANSWER CANCELS THE WHOLE CLICK. *** The original's handle_Building @0x76b39 is
            // `if (ExecuteDialog(msgId, 0) == -1) goto cleanup;` — no town scene, no
            // inventory, nothing. The refusal leaf says so itself with a `SetReturnValue` of -1,
            // and the armourer is the case in hand: told "Go away! I am very, very busy", the port
            // used to walk into his shop anyway because this result was discarded.
            //
            // The value only reads as -1 because the extractor now signs it; it arrived as 65535
            // until 2026-09-13, which is why nothing could have tested this. See TASK-467.
            if (speaks && FixedObjectClick.AnswerCancelsClick(await _dialog.ShowById((int)dialogId))) {
                return;
            }

            switch (outcome) {
                case FixedObjectClick.Outcome.EntersTownScene:
                    // The pair is handed over as it stands: GdsSceneRules.UnpackScene, which
                    // LocationScenePlayer applies on the way in, owns the high-byte convention.
                    if (_locations != null) {
                        await _locations.RunAsync(hotspot.GdsNumber, hotspot.GdsLetter);
                    }

                    return;

                case FixedObjectClick.Outcome.OpensInventory: {
                    // *** ON THE CLICKED OBJECT'S OWN CONTAINER. *** The original's handle_Building @0x76b39 is
                    // `inventoryScreen_run(actor, 0, 0)` with `actor` the object's record
                    // from GetContainerAtLocation — so an inn opens on its own shelf, and a container
                    // with a shop subrecord IS the shop. Pushing the singleton screen unbound showed
                    // whatever it was last set to: at Tyr-Sog's inn, "What would you like?" opened a
                    // member's pack and no food could be bought (TASK-555).
                    GameData.Resources.Inventory.RuntimeContainer runtime =
                        _session.GetLiveContainerAt(_session.CurrentZone, bakX, bakY);
                    if (runtime != null && _inventoryMenu != null && _navigator != null) {
                        // No "robbed while away?" here: handle_Building (@0x76b39)
                        // never calls actor_maybeEmptyStashByExposure (TASK-1104).
                        // The inventory screen writes the container's open event as it comes up, on every
                        // container with a hotspot subrecord (inventoryScreen_run @0x546f3). The chest path writes it too; the zone-3
                        // house1 shelf, opened through its dialog (flag 2), sets 7993 only here (TASK-1216).
                        int openEvent = ContainerInteractionHandler.OpenEventKeyOf(
                            _session.GetContainerAt(_session.CurrentZone, bakX, bakY));
                        if (openEvent != 0) {
                            _session.SetGlobalFlag(openEvent, true);
                        }
                        _inventoryMenu.SetContainer(runtime, entity.EntityType);
                        await _navigator.Push(_inventoryMenu);
                    }

                    return;
                }

                case FixedObjectClick.Outcome.NothingToDo:
                    await _dialog.ShowById(FixedObjectClick.NothingToDoDialog);

                    return;

                default:
                    // Refused, Locked and MessageOnly have already said their piece, or have nothing
                    // to say. MessageOnly is the original game's cleanup after the message: no warp, no
                    // inventory, nothing more (TASK-550).
                    return;
            }
        }

        /// <summary>
        /// Runs the building's lock and reports whether it gave way — the ladder's and the door's
        /// flow with the building's context (picklock mode 2). No keys and no picks is the
        /// original's own refusal (0x56), said instead of opening an empty screen.
        /// </summary>
        private async UniTask<bool> LockOpensAsync(int difficulty) {
            if (_inventoryMenu == null || _navigator == null) {
                return false;
            }

            if (!await _inventoryMenu.AskToOpenLockAsync(
                    GameData.Resources.Character.LockPicking.LockContext.Building)) {
                return false;
            }

            if (!_inventoryMenu.SetLock(difficulty)) {
                await _dialog.ShowById(GameData.Resources.Character.PicklockWorkingSet.NothingToTryDialog);

                return false;
            }

            // Push returns on SHOW; the answer comes from the screen (InventoryMenu.LockOutcomeAsync).
            await _navigator.Push(_inventoryMenu);

            return await _inventoryMenu.LockOutcomeAsync();
        }

        /// <summary>
        /// The global the gate argument is published through.
        /// </summary>
        /// <remarks>
        /// The original writes <c>global_30000_evtArgCount</c> (handle_Building @0x76b39 for the gate for the
        /// describe), GameState field +0 = global 30000 = the dialogs' Var 0, which is what 0x60's
        /// arms and the entry messages test. This was 30011, a global nothing reads, so every
        /// building was described by arm 0, "Private residence" (TASK-1123).
        /// </remarks>
        private const int GdsDialogArgument = GameData.Resources.GameState.GameStateEventFields.FieldBase;
    }
}
