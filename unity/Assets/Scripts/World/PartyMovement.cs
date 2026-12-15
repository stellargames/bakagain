namespace BakAgain.World {
    using System;
    using System.Collections.Generic;
    using BakAgain.Core;
    using BakAgain.Core.Services;
    using BakAgain.World.Collision;
    using BakAgain.World.Converters;
    using GameData;
    using GameData.Resources.Character;
    using GameData.Resources.Config;
    using GameData.Resources.World;
    using UnityEngine;

    /// <summary>
    /// Applies faithful single-zone movement to <see cref="GameSession"/> (the source of
    /// truth for the party pose) and syncs the world camera. Step distance / turn angle come
    /// from MOVEMENT.DAT keyed by the player's Preferences StepSize/TurnSize (the config — the
    /// original resolves them from pConfiguration, not the save).
    ///
    /// <para>This is <c>MoveParty_impl</c> (<c>MoveParty_impl</c> @0x71902): probe
    /// the destination point for walkable ground, take the step, follow the terrain height, then run
    /// the hotspot pass — which may undo the step. A blocked <b>forward</b> step pivots the party
    /// toward the nearest opening instead of moving; a blocked backward step just bumps.
    /// See docs/specs/collision-system.md §2.</para>
    ///
    /// <para><b>Deliberate deviation</b> from the original, in the pivot only — see spec §10.1. The DOS
    /// sweep quantised the correction to the player's turn-stride and searched out to ±90°; this one
    /// finds the smallest correction that clears, to 1°, and refuses anything past 45°. Everything
    /// else on this path stays faithful.</para>
    ///
    /// <para>When no <see cref="ProximityWorld"/> is supplied (debug scenes, pure movement tests) the
    /// party moves unconditionally, as it did before collision existed.</para>
    /// </summary>
    public sealed class PartyMovement {
        /// <summary>The dull "you can't go that way" thud — <c>audio_PlaySound(0x31)</c>.</summary>
        public const int BumpSoundId = 0x31;

        private readonly GameSession _session;
        private readonly MovementData _movement;
        private readonly IPreferencesService _preferences;
        private readonly Camera _camera;
        // Zone-def camera setup (resource_loadZoneDataFiles @ 0x7313b): eye altitude in BaK units
        // and pitch in BaK angle space. The altitude is the base the sampled terrain height adds to.
        private readonly int _cameraHeightZ;
        private readonly ushort _cameraPitch;
        private readonly ProximityWorld _collision;
        private readonly Func<int, int, bool> _hotspotPass;
        private readonly Action<int> _playSfx;
        private readonly bool _underground;
        private readonly GameClock _clock;
        private readonly Action<int> _showDialog;

        /// <summary>
        /// Raised for every step the world counts — <c>MoveParty_impl</c> returning 1: a
        /// step that stands, one a hotspot rolled back, and a refused step that pivots. The argument is
        /// how many such events make one preference step (1 in Classic; an Enhanced glide step is a
        /// part of one).
        /// </summary>
        /// <remarks>
        /// Deliberately carries no distance: a rolled-back step and a pivot move nobody, and the
        /// original still counts them (TASK-1018). Anything that needs the distance should diff the
        /// session position across the call.
        /// </remarks>
        public Action<int> Stepped;

        // The terrain kind the last completed step CROSSED. Held rather than acted on, because the
        // original falls on the world-loop iteration AFTER the crossing is recorded — which is what
        // gives the step onto the pit a frame to render before the floor disappears.
        private int _pendingCrossingKind = -1;

        /// <summary>Current eye altitude: zone DefaultCameraZ plus the ground height under the party.</summary>
        private int _eyeZ;

        public PartyMovement(GameSession session, MovementData movement, IPreferencesService preferences,
            Camera camera, int cameraHeightZ, ushort cameraPitch,
            ProximityWorld collision = null, Func<int, int, bool> hotspotPass = null,
            Action<int> playSfx = null, bool underground = false, GameClock clock = null,
            Action<int> showDialog = null) {
            _session = session;
            _movement = movement;
            _preferences = preferences;
            _camera = camera;
            _cameraHeightZ = cameraHeightZ;
            _cameraPitch = cameraPitch;
            _collision = collision;
            _hotspotPass = hotspotPass;
            _playSfx = playSfx;
            _underground = underground;
            _clock = clock;
            // Optional: the only thing the fall needs that movement does not already own.
            _showDialog = showDialog;
            _eyeZ = cameraHeightZ;
        }

        public void MoveForward() => Step(forward: true, _preferences.Current.StepSize);
        public void MoveBackward() => Step(forward: false, _preferences.Current.StepSize);
        /// <summary>
        /// Enhanced free look (spec 2026-10-08 section 4): true lets the heading be anything and makes road
        /// travel read the nearest compass point. Null or false is the faithful game.
        /// </summary>
        public Func<bool> FreeHeading { get; set; }

        /// <summary>
        /// Enhanced (TASK-1050): true ends road travel when a travel step finds no road to follow,
        /// and the same press walks on. Null or false is the original, which stays engaged and
        /// refuses every step until the button is clicked.
        /// </summary>
        public Func<bool> LeaveRoadWhenItEnds { get; set; }

        /// <summary>View-only pitch offset in BaK angle units. Never saved, never read by a rule.</summary>
        public short LookPitch { get; set; }

        /// <summary>
        /// Enhanced travel (TASK-1056): degrees the view should tilt down to keep a clickable thing at
        /// the party's feet in sight (<see cref="NearObjectTilt"/>). Null is the original: no tilt.
        /// </summary>
        public Func<float> NearTiltTarget { get; set; }

        // The tilt shown, degrees down, eased toward the target; view only, like LookPitch.
        private float _nearTilt;

        /// <summary>How fast the near tilt follows its target, degrees a second.</summary>
        private const float NearTiltSpeed = 60f;

        /// <summary>One frame of the near tilt: ease toward <see cref="NearTiltTarget"/>.</summary>
        public void TickNearTilt(float seconds) {
            float target = NearTiltTarget?.Invoke() ?? 0f;
            if (Mathf.Approximately(target, _nearTilt)) {
                return;
            }
            _nearTilt = Mathf.MoveTowards(_nearTilt, target, NearTiltSpeed * seconds);
            if (_camera != null && !CameraSuspended) {
                _camera.transform.rotation = CameraRotation();   // the view only: the party did not move
            }
        }

        /// <summary>The heading road travel probes with: identity unless <see cref="FreeHeading"/>.</summary>
        public ushort TravelHeading(ushort heading) =>
            FreeHeading?.Invoke() == true ? RoadTravel.SnapToStride(heading, RoadTravel.CompassStep) : heading;

        /// <summary>Free look's turn: what <see cref="Turn"/> does, to an arbitrary heading.</summary>
        public void LookTo(ushort heading) {
            if (CameraIsAnimating) {
                return;
            }
            _swingYaw = null;
            _session.Rotation = unchecked((short)heading);
            SyncCamera();
        }

        private const float AngleUnitsPerDegree = 65536f / 360f;

        /// <summary>
        /// One free-look drag delta: turn the real heading by <paramref name="yawDegrees"/> (positive
        /// turns right) through <see cref="LookTo"/>, and pitch the view by
        /// <paramref name="pitchDegrees"/> (positive looks up), easing towards ±<paramref name="pitchMaxDegrees"/>
        /// (<see cref="EasePitch"/>). Both are scaled by the turn size, relative to Medium.
        /// </summary>
        public void ApplyLook(float yawDegrees, float pitchDegrees, float pitchMaxDegrees) {
            // The Preferences turn size is the look's sensitivity too: Small halves it, Large doubles it.
            float scale = _movement.TurnAngleFor(_preferences.Current.TurnSize) / (float)_movement.TurnAngleFor(TurnSize.Medium);
            yawDegrees *= scale;
            pitchDegrees *= scale;
            int yaw = (ushort)_session.Rotation - Mathf.RoundToInt(yawDegrees * AngleUnitsPerDegree);
            LookTo(unchecked((ushort)yaw));
            // The zone's own camera tilt counts towards the max, so the sum never passes straight up/down.
            float max = Mathf.Max(1f, pitchMaxDegrees - Mathf.Abs(unchecked((short)_cameraPitch)) / AngleUnitsPerDegree);
            LookPitch = (short)Mathf.RoundToInt(EasePitch(LookPitch / AngleUnitsPerDegree, pitchDegrees, max)
                * AngleUnitsPerDegree);
            SyncToCamera();
        }

        /// <summary>
        /// The pitch after a drag of <paramref name="dragDegrees"/> from <paramref name="pitchDegrees"/>:
        /// the drag moves along <c>max * tanh(u / max)</c>, so near level it pitches one for one and
        /// the view slows the further up or down it looks, never reaching <paramref name="maxDegrees"/>.
        /// Undoing a drag returns to the same pitch.
        /// </summary>
        public static float EasePitch(float pitchDegrees, float dragDegrees, float maxDegrees) {
            float p = Mathf.Clamp(pitchDegrees / maxDegrees, -0.9999f, 0.9999f);
            float u = 0.5f * Mathf.Log((1f + p) / (1f - p)) * maxDegrees;   // atanh, in drag degrees
            return maxDegrees * Mathf.Clamp((float)System.Math.Tanh((u + dragDegrees) / maxDegrees), -0.9999f, 0.9999f);
        }

        /// <summary>
        /// Drop the free-look pitch: a fight (the battle camera is level in the original) or free look
        /// turned off must leave the faithful, level view. A no-op when already level.
        /// </summary>
        public void LevelLook() {
            if (LookPitch == 0) {
                return;
            }
            LookPitch = 0;
            SyncToCamera();
        }

        public void TurnLeft() => Turn(turnViewLeft: true);
        public void TurnRight() => Turn(turnViewLeft: false);

        /// <summary>Whether road-following ("travel") mode is engaged.</summary>
        /// <remarks>
        /// <b>It lives on the session because it lives in the save</b> (body offset 50,
        /// <c>bIsAutoTravelling</c>). Four of the shipped chapter-1 saves carry it set, and with it
        /// set the original refuses every step that would leave the road — so a port that kept this
        /// as its own field would start every load with the party free to walk anywhere and disagree
        /// with the original about the map. Measured at (670400, 1066800) on 2026-09-12: all eight
        /// headings refused with the flag on, all four cardinals walking the moment it is off.
        /// TASK-422.
        /// </remarks>
        public bool IsTravelling {
            get => _session.IsAutoTravelling;
            private set => _session.IsAutoTravelling = value;
        }

        /// <summary>
        /// Whether the travel control should be offered right now: not already travelling, and
        /// standing on road or bridge (spec §3.5).
        /// </summary>
        public bool CanEngageTravel() {
            if (_collision == null || IsTravelling) {
                return false;
            }
            // *** THE GATE IS THE SNAP, AND IT SAMPLES CELL CENTRES. ***
            // This used to scan the party's RAW position for a road kind, which is a test the
            // original does not have. `worldMove_stepOnceAlongAxis` (@0x72935) engages
            // by *attempting the step* -- `if (worldMove_tryStepAlongAxis() == 0) return 0;` --
            // and that goes straight to `worldMove_findFreePositionNear` , which writes the
            // party's own CELL CENTRE into the position and queries there before trying any
            // neighbour. It never asks about the raw position at all.
            //
            // Splitting the two let them disagree: standing off-centre inside a road cell, the raw
            // sample came back non-road and the button refused while the snap -- run a moment later
            // by TryEngageTravel -- would have found the road at distance 0. That is TASK-554's
            // "nearest road: ... = 0 cell(s)" with engage=False, measured from four directions.
            //
            // Asking TryEngage is therefore not a shortcut, it is the original's own predicate.
            _collision.BuildCandidates(_session.PositionX, _session.PositionY, DetailLevel);

            return RoadTravel.TryEngage(_session.PositionX, _session.PositionY, IsRoadAt, out _, out _);
        }

        /// <summary>
        /// Whether the follow-road BUTTON is live: the ground under the party's own position is
        /// road or bridge.
        /// </summary>
        /// <remarks>
        /// <c>updateMovementButtonGate</c> (@0x6c97b) gates the menu entry on
        /// <c>g_nWorldCrossingKind</c>, which every move, zone load and teleport landing writes for
        /// the party's own position (MoveParty_impl @0x71902 and worldMove_applyCameraCrossing @0x71b0f and TryMoveStep @0x71f54 and TryAutoTravelStep @0x71fbc). <see cref="CanEngageTravel"/>
        /// is the ACTION's predicate — the snap — and is more lenient off-centre in a road cell,
        /// where the original's button cannot be clicked at all (menu_resolveHoverAndClick @0x2c97f).
        /// </remarks>
        public bool StandsOnRoad() {
            _collision.BuildCandidates(_session.PositionX, _session.PositionY, DetailLevel);
            return IsRoadAt(_session.PositionX, _session.PositionY);
        }

        /// <summary>
        /// Engage travel: snap to the centre of a nearby road cell. Fails, and leaves the party where
        /// it was, when nothing road-like is adjacent.
        /// </summary>
        public bool TryEngageTravel() {
            if (!CanEngageTravel()) {
                return false;
            }
            if (!RoadTravel.TryEngage(_session.PositionX, _session.PositionY, IsRoadAt,
                    out int snapX, out int snapY)) {
                return false;
            }

            _session.PositionX = snapX;
            _session.PositionY = snapY;
            if (_collision.TryScan(snapX, snapY, out _, out int groundZ)) {
                SetEyeHeight(groundZ);
            }
            IsTravelling = true;
            SyncCamera();
            return true;
        }

        /// <summary>
        /// A larger step size while travelling re-snaps to a road cell, or ends travel when none is
        /// near: worldMove_applyRegionChapterTransition (@0x718a8).
        /// </summary>
        public void ResnapTravel() {
            if (!IsTravelling) {
                return;
            }
            IsTravelling = false;
            TryEngageTravel();
        }

        /// <summary>Leave travel mode. Pressing the travel control again, or any failed step.</summary>
        public void DisengageTravel() => IsTravelling = false;

        /// <summary>Road/bridge test at a world position, for <see cref="RoadTravel"/> and the town approach walk.</summary>
        public bool IsRoadAt(int x, int y) =>
            _collision != null && _collision.TryScan(x, y, out int kind, out _) && RoadTravel.IsRoadKind(kind);

        /// <summary>
        /// <c>g_nWorldStepSpeed</c>: the Preferences step as MOVEMENT.DAT resolves it, before any
        /// underground quartering — what the town approach walk paces itself by (approachWalkToScenePosition @0x6dc6a).
        /// </summary>
        public int WorldStepSpeed => _movement.StepDistanceFor(_preferences.Current.StepSize);

        /// <summary><c>g_nWorldGridStride</c>: the Preferences turn angle, which the town approach
        /// walk turns by one frame at a time (HandleMoveEvent @0x71aae).</summary>
        public int WorldTurnStride => _movement.TurnAngleFor(_preferences.Current.TurnSize);

        /// <summary>Whether this zone is an underground one (<c>g_game_mode == 2</c>).</summary>
        public bool Underground => _underground;

        /// <summary>The collision world the step gate probes — for the dev hook's path query only.</summary>
        internal ProximityWorld Collision => _collision;

        /// <summary>
        /// A step a hotspot pass is turning back, held open for the pass to finish on its own time.
        /// </summary>
        /// <remarks>
        /// The original turns a step back only after <c>dispatchTriggers_phase1</c> has returned
        /// (MoveParty_impl @0x71902), and a town gate asks its question inside that call — so the question
        /// is asked with the party on the gate. The step's time is charged by the world loop after the
        /// dispatch pass, i.e. after the town (MainGameLoop @0x6c1da). Our pass cannot block, so the gate
        /// takes the step and finishes it: <see cref="RollBack"/> after the answer, <see cref="Charge"/>
        /// after the visit. Each runs once. A zone border does the same around its crossing (TASK-910).
        /// </remarks>
        public sealed class HeldStep {
            private Action _rollBack;
            private PartyMovement _owner;
            private readonly PartyMovement _mover;
            private readonly StepSize _size;

            internal HeldStep(Action rollBack, PartyMovement owner, StepSize size) {
                _rollBack = rollBack;
                _owner = owner;
                _mover = owner;
                _size = size;
            }

            /// <summary>
            /// The camera is on the point the party stepped onto. Under continuous walking the held
            /// step glides there like any other (TASK-977), so whoever holds it asks once this is
            /// true; a Classic step snaps, so it is true at once.
            /// </summary>
            public bool Arrived => !_mover._glideStepping && !_mover.IsGliding;

            /// <summary>Puts the party back where it stepped from.</summary>
            public void RollBack() {
                Action a = _rollBack;
                _rollBack = null;
                if (_mover._held == this) {
                    _mover._held = null;
                }
                if (a != null) {
                    _mover._stepTurnedBack = true;
                }
                a?.Invoke();
            }

            /// <summary>Charges the step's time, rolling it back first if that has not happened.</summary>
            /// <param name="chargedIn">The movement of the zone the party is in now, when a zone crossing
            /// has replaced the one that took the step: the world loop charges at the rate of the zone
            /// it is then in, quartered underground (MainGameLoop @0x6c1da, after the crossing).</param>
            public void Charge(PartyMovement chargedIn = null) {
                RollBack();
                PartyMovement owner = _owner;
                _owner = null;
                if (owner != null) {
                    (chargedIn ?? owner).AdvanceClockForStep(stepStands: false, _size);
                }
            }
        }

        // The step a gate or a border is holding until it is answered: no step follows it meanwhile.
        private HeldStep _held;

        // Non-null only while a step's hotspot pass runs: how to turn that step back.
        private Action _stepRollBack;
        private bool _stepHeld;
        // Set once the step in progress has been put back: it never stood, so its tick never advanced.
        private bool _stepTurnedBack;
        // The step size the step in progress was taken at: the preference, or Small for a glide step.
        private StepSize _stepSize;

        /// <summary>
        /// Called from inside a hotspot pass to finish the step being turned back itself. Null when no
        /// step is in progress (a pass a dialog requested), where there is nothing to hold.
        /// </summary>
        /// <summary>
        /// The step being passed has started a fight: its time is charged when the fight is over,
        /// not now. The world loop runs the pending pass, the fight included, and only then
        /// advances the clock and its upkeep (MainGameLoop @0x6c1da; TASK-1112). Only meaningful
        /// during a hotspot pass.
        /// </summary>
        public void DeferStepTime() {
            if (_stepRollBack != null) {
                _deferNextCharge = true;
            }
        }

        /// <summary>Charges a step <see cref="DeferStepTime"/> kept back; nothing if none was.</summary>
        public void ChargeDeferredStep() {
            Action charge = _deferredCharge;
            _deferredCharge = null;
            charge?.Invoke();
        }

        private bool _deferNextCharge;
        private Action _deferredCharge;

        /// <summary>How many times the step has been held; a later holder owns the step's charge.</summary>
        public int HoldsTaken { get; private set; }

        public HeldStep HoldStep() {
            if (_stepRollBack == null) {
                return null;
            }
            HoldsTaken++;
            _stepHeld = true;
            return _held = new HeldStep(_stepRollBack, this, _stepSize);
        }

        /// <summary>
        /// Runs the hotspot pass on the step just taken. True keeps the step; false means it was turned
        /// back — now, or later by whoever held it (<see cref="HoldStep"/>).
        /// </summary>
        private bool RunHotspotPass(Action rollBack) {
            if (_hotspotPass == null) {
                return true;
            }
            _deferNextCharge = false;
            _stepRollBack = rollBack;
            _stepHeld = false;
            _stepTurnedBack = false;
            bool keep;
            try {
                keep = _hotspotPass(_session.PositionX, _session.PositionY);
            } finally {
                _stepRollBack = null;
            }
            bool held = _stepHeld;
            _stepHeld = false;
            if (!keep && !held) {
                rollBack();
                AdvanceClockForStep(stepStands: false, _stepSize);
            }
            return keep;
        }

        /// <summary>
        /// One travelling step: a whole cell along the road, then the bend if there is one.
        /// </summary>
        /// <remarks>
        /// Any refusal disengages, which is the original's rule — travel is a mode you fall out of
        /// rather than one that stalls in place. A fork disengages too: the road genuinely continues,
        /// but the party will not choose for you.
        /// <para>The original's step-tick (<c>1600 / stepSize</c>) is a <i>pacing</i> device: it
        /// counts frames while the party slides between cell centres. Our step is discrete — one
        /// input, one cell — so there is nothing to pace and no tick is kept. Distance per step is
        /// unaffected; only the animation between them differs.</para>
        /// </remarks>
        private bool TravelStep(bool forward, StepSize size) {
            ushort raw = unchecked((ushort)_session.Rotation);
            ushort heading = TravelHeading(raw);
            ushort probeHeading = forward ? heading : unchecked((ushort)(heading + 0x8000));

            _collision.BuildCandidates(_session.PositionX, _session.PositionY, DetailLevel);

            (int probeX, int probeY) = RoadTravel.ProbeOrigin(
                _session.PositionX, _session.PositionY, probeHeading);
            // *** THE HEADING MUST BE AN EXACT COMPASS VALUE, NOT MERELY ON A LATTICE LINE. ***
            // `TryAutoTravelStep` switches on the heading itself — `case R3D_DEG(0)`,
            // `R3D_DEG(45)`, ... — and its `default:` is `return 0`, the same refusal a
            // wrong-lattice-line position gets. The original never needed the test to bite because
            // it could not hold any other heading; the remake's by-the-degree pivot can, and without
            // this the party travelled along the TRUNCATED compass direction instead — measured
            // 2026-09-13 at (671200, 823200): heading 64000 stepped a clean +1600/+1600 north-west
            // while facing four degrees off it. Refusing here hands the press to the sweep below,
            // which puts the party back on the lattice.
            if (!RoadTravel.IsCompassHeading(probeHeading)
                || !RoadTravel.IsOnLatticeLine(probeHeading, _session.PositionX, _session.PositionY)
                || !RoadTravel.ProbeAdjacentCell(probeX, probeY, probeHeading, IsRoadAt)) {
                // *** A REFUSED TRAVEL STEP TURNS THE PARTY; IT DOES NOT END TRAVEL. ***
                // `MoveParty_impl`'s L_fail is shared by the walking and the
                // road-following branches, and the `mode == 1` sweep that follows is what puts the
                // party back on the road. Nothing there touches `nWorldStepPending`: the only
                // writers that clear it are `finishPartyMovementAndUpdateGate` (the button, a fled fight and the end of a
                // trap fight, the original's combTrigger_phase2 @0x7409d; TASK-1219) and the step-speed change at the original's worldMove_applyRegionChapterTransition @0x718a8.
                //
                // Measured 2026-09-12 at (671200, 823200), a save parked on a DIAGONAL road: the
                // original refuses the press at heading 0, turns to the diagonal, and the next
                // press steps +400/+400. At (670400, 1066800), off the road, it refuses all eight
                // headings and stays engaged through every one until the button is clicked.
                bool fork = false;
                if (forward && TrySweepRoadHeading(heading, out ushort swept, out fork)) {
                    BeginSwing();
                    _session.Rotation = unchecked((short)swept);
                    // The turn is still the step for the world, as the free-walk pivot is: the move
                    // returns 1 and the loop charges the clock and steps the roamers
                    // (MoveParty_impl @0x71902, the original's MainGameLoop @0x6c1da; TASK-1112). No cell tick.
                    AdvanceClockForStep(stepStands: false, size);
                    SyncCamera();

                    return false;
                }

                // Enhanced (TASK-1050): no road to follow either way, so the mode is dropped and the
                // press walks. Faithfully it stays lit and refuses every press with only the bump.
                // A junction is not an end: the road goes on both ways and the party bumps, as in
                // the original (forum p=34, TASK-1076).
                if (!fork && LeaveRoadWhenItEnds?.Invoke() == true) {
                    DisengageTravel();
                    return Step(forward, size);
                }

                Bump();
                return false;
            }

            int savedX = _session.PositionX;
            int savedY = _session.PositionY;
            int savedEye = _eyeZ;

            // *** THE CELL IS THE PROBE DISTANCE, NOT THE STEP. ***
            // `TryAutoTravelStep` probes a whole cell ahead
            // (`checkOffsetMoveCollision`, offset 0x640) and then moves by
            // `advancePositionByHeading(pos, heading, step)` — the ordinary world step
            // speed, quartered underground exactly as walking is. Stepping a whole cell made
            // travel four times too fast at the default step size: measured at (671200, 823200),
            // the original moves +400/+400 per press along that diagonal road and the port moved
            // +1600/+1600.
            //
            // It also keeps `IsOnCellCentre` below meaning what the original's
            // `% 0x640 == 0x320` means: a landing on a cell centre, which now happens every fourth
            // step rather than on every one.
            int travelStep = _movement.StepDistanceFor(size);
            if (_underground) {
                travelStep >>= 2;
            }
            (int dx, int dy) = RoadTravel.AxisOffset(probeHeading, travelStep);
            _session.PositionX = savedX + dx;
            _session.PositionY = savedY + dy;
            if (heading != raw) {
                _session.Rotation = unchecked((short)heading);
            }
            if (_collision.TryScan(_session.PositionX, _session.PositionY, out _, out int groundZ)) {
                SetEyeHeight(groundZ);
            }

            if (!RunHotspotPass(() => {
                    // Same rule as a walking step: whatever fired happens where the party stood, so the
                    // step is rolled back. Travel is NOT ended — the original's MoveParty_impl @0x71902 restores the position
                    // and returns 1 without touching the flag.
                    _session.PositionX = savedX;
                    _session.PositionY = savedY;
                    if (heading != raw) {
                        _session.Rotation = unchecked((short)raw);
                    }
                    _eyeZ = savedEye;
                    _session.PositionZ = savedEye;
                    SyncCamera();
                })) {
                return false;
            }

            if (RoadTravel.IsOnCellCentre(_session.PositionX, _session.PositionY)) {
                RoadSweep sweep = RoadTravel.FindContinuation(
                    _session.PositionX, _session.PositionY, heading, !forward, IsRoadAt, out ushort target);
                if (sweep == RoadSweep.Turn) {
                    BeginSwing();
                    _session.Rotation = unchecked((short)target);
                }
                // No else: a road that simply ends leaves the party engaged and stationary, and the
                // next press runs the refusal arm above — which sweeps, and failing that bumps.
                // Ending travel here would be the port deciding for the player.
            }

            AdvanceClockForStep(stepStands: true, size);
            SyncCamera();
            return true;
        }

        /// <summary>
        /// Push the current GameSession pose into the camera. Called once for
        /// initial framing (via the world build) and after every move/turn. With collision data
        /// loaded it also samples the ground under the party first — <c>worldMove_applyCameraCrossing</c>.
        /// </summary>
        public void SyncToCamera() {
            if (_collision != null) {
                _collision.BuildCandidates(_session.PositionX, _session.PositionY, DetailLevel);
                if (_collision.TryScan(_session.PositionX, _session.PositionY, out _, out int groundZ)) {
                    SetEyeHeight(groundZ);
                }
            }
            SyncCamera();
        }

        /// <summary>
        /// The cell tick the step being taken sets if it stands, for the dispatch pass to read.
        /// </summary>
        /// <remarks>
        /// The original advances the tick inside the move (MoveParty_impl @0x71902), before the world loop
        /// runs the dispatch pass that reads it (MainGameLoop @0x6c1da, the original's combTrigger_phase2 @0x7409d). The port's pass runs
        /// inside the step and the tick is stored after it (or after the fight), so the pass asks here
        /// rather than reading the previous step's stored value (TASK-1223 D2). A pass with no step in
        /// progress (one a dialog requested: the world loop's <c>moved == 0</c> arm) reads the stored value,
        /// since nothing advanced it. Nor does a step already turned back: the original advances the tick only on
        /// a kept step (MoveParty_impl @0x71902) and restores the position without it .
        /// </remarks>
        public int TickIfTheStepStands() =>
            _session == null ? WorldStepTick.OnBoundary
            : _stepRollBack == null || _stepTurnedBack ? _session.TileBoundaryCrossed
            : NextTick(_stepSize).Tick;

        // The counter, the tick and the glide part a standing step of `size` moves to.
        private (int Count, int Tick, int GlidePart) NextTick(StepSize size) {
            StepSize preference = _preferences.Current.StepSize;
            int parts = System.Math.Max(1,
                _movement.StepDistanceFor(preference) / System.Math.Max(1, _movement.StepDistanceFor(size)));
            int part = _glideParts % parts;
            if (part + 1 < parts) {
                return (_session.SubTileStepCount, 0, part + 1);
            }
            // The UNQUARTERED distance on purpose: g_nWorldStepSpeed is what Load_movement.dat
            // resolved from the preference, and the underground quartering is applied at the
            // step site, never to it. So underground the boundary still falls every four presses
            // — 400 units rather than 1600. That looks like an oversight and is the original's.
            (int count, int tick) = WorldStepTick.Advance(
                _session.SubTileStepCount, _movement.StepDistanceFor(preference));
            return (count, tick, 0);
        }

        /// <summary>
        /// A completed step costs game time. The world loop advances the clock by
        /// <c>g_lWorldTimePerStep</c> right after the hotspot pass runs,
        /// and by a quarter of it underground
        /// (<c>g_game_mode == 2</c>) — the same quartering the step distance gets. The value is
        /// MOVEMENT.DAT's third array indexed by the <b>step-size</b> preference, exposed by the
        /// extractor as real seconds; the clock counts 2-second ticks, hence the halving.
        ///
        /// <para>Called only where the step actually happened — including the case a hotspot
        /// reverted, because the original advances after the pass and never rolls time back. A
        /// blocked step that only pivots (free walk or road) calls it too: the L_fail sweep returns 1
        /// and the loop charges the step (MoveParty_impl @0x71902, the original's MainGameLoop @0x6c1da; TASK-1018,
        /// TASK-1112).</para>
        /// </summary>
        /// <param name="stepStands">
        /// Whether the party KEPT the ground it moved onto. A hotspot that fires rolls the step back,
        /// and the two halves of this method treat that differently — which is why it is a required
        /// argument rather than a defaulted one: a new call site has to decide.
        /// </param>
        private void AdvanceClockForStep(bool stepStands, StepSize size) {
            if (_deferNextCharge) {
                _deferNextCharge = false;
                _deferredCharge = () => AdvanceClockForStep(stepStands, size);
                return;
            }
            // *** Raised ABOVE the clock guard. *** This method is the one place every successful
            // move funnels through, which makes it the "a step happened" signal as much as a clock
            // advance — but it returns early without a clock, and a listener that only fires when
            // the game happens to have one is a bug waiting for the test that omits it.

            // *** THE MOVEMENT-CELL TICK ADVANCES ONLY ON A STEP THAT STANDS, AND THE CLOCK ALWAYS
            // DOES. *** The original's MoveParty_impl @0x71902 puts worldMove_advanceStepTick() inside the branch
            // where dispatchTriggers_phase1 kept the move, and the revert branch below it
            // returns without touching the tick — while the clock is advanced by the world loop
            // (MainGameLoop @0x6c1da) after the pass either way. A single "a step happened" signal driving
            // both would hand the party a cell boundary for a step they did not take.
            // *** A GLIDE STEP IS A FRACTION OF A PREFERENCE STEP (TASK-966). *** Enhanced
            // continuous walking moves in Small steps whatever the preference, so `parts` of them
            // make one preference step. The cell tick and the clock are both kept in preference
            // steps: the tick advances once per `parts` standing glide steps (exactly a Classic
            // step's advance, so the saved counter keeps its meaning) and is 0 on the ones between,
            // and the preference step's time is spread over its parts so `parts` of them cost
            // exactly one Classic step. A Classic step is one part of one: unchanged.
            StepSize preference = _preferences.Current.StepSize;
            int parts = System.Math.Max(1,
                _movement.StepDistanceFor(preference) / System.Math.Max(1, _movement.StepDistanceFor(size)));
            // *** Raised ABOVE the clock guard. *** This method is the one place every counted step
            // funnels through, which makes it the "a step happened" signal as much as a clock advance.
            Stepped?.Invoke(parts);
            int part = _glideParts % parts;
            if (stepStands && _session != null) {
                (_session.SubTileStepCount, _session.TileBoundaryCrossed, _glideParts) = NextTick(size);
            }

            if (_clock == null || _uncharged) {
                return;
            }
            long ticks = _movement.SecondsPerStepFor(preference) / 2;
            if (_underground) {
                ticks /= 4;
            }
            _clock.Advance(ticks * (part + 1) / parts - ticks * part / parts);
        }

        // Set for the step onto a pit, which the world loop never charges (see Step).
        private bool _uncharged;

        // Standing glide steps taken towards the current preference step (0 in Classic).
        private int _glideParts;

        /// <summary>
        /// Runs a hotspot pass a dialog asked for, if one is outstanding and nothing moved.
        /// </summary>
        /// <remarks>
        /// <c>dispatchTriggers_phase1</c> under the world loop's
        /// <c>if (moved == 0 &amp;&amp; flag != 0)</c> guard — a dialog that has just set a flag or
        /// filled a container wants the tile under the party re-evaluated without waiting for a step.
        /// One-shot: the request is cleared before the pass runs, so a pass that raises another
        /// dialog cannot leave the request standing and loop.
        /// </remarks>
        public void RunRequestedHotspotPass() {
            // Held, not dropped, while a conversation is still playing: the travel screen owns input
            // for a frame between two of its pages, and that is not the world loop resuming.
            if (!_session.HotspotPassRequested || _session.DialogsPlaying > 0) {
                return;
            }

            _session.HotspotPassRequested = false;
            _hotspotPass?.Invoke(_session.PositionX, _session.PositionY);
            // The pass counts as the loop's step: one world step of time, a quarter underground
            // (MainGameLoop @0x6c1da, the original's map_runFullMapLoop @0x6d49f).
            if (_clock != null) {
                long ticks = _movement.SecondsPerStepFor(_preferences.Current.StepSize) / 2;
                _clock.Advance(_underground ? ticks / 4 : ticks);
            }
        }

        /// <returns>True when the party moved and KEPT the ground: false for a pivot, a bump, or a
        /// step a hotspot turned back (or is holding).</returns>
        private bool Step(bool forward, StepSize size) {
            if (CameraIsAnimating) {
                return false;
            }
            _stepSize = size;

            if (IsTravelling && _collision != null) {
                return TravelStep(forward, size);
            }

            // Faithful to the original: step distance is resolved from the config (Preferences), not
            // the save game — Load_movement.dat @ 0x71790 indexes MOVEMENT.DAT by config.stepSize, and
            // dialog_Preferences re-resolves it live. Read Current each move so a Preferences change
            // takes effect on the very next step. (A glide passes Small; see Glide.)
            int step = _movement.StepDistanceFor(size);
            if (_underground) {
                step >>= 2; // g_game_mode == 2: quarter step underground
            }

            ushort heading = unchecked((ushort)_session.Rotation);
            // Mode 4 (backward) probes and moves along the reversed heading; there is no separate
            // negative-step path in the original.
            ushort probeHeading = forward ? heading : unchecked((ushort)(heading + 0x8000));

            if (_collision == null) {
                var (fdx, fdy) = MovementMath.StepDelta(probeHeading, step);
                _session.PositionX += fdx;
                _session.PositionY += fdy;
                AdvanceClockForStep(stepStands: true, size);
                SyncCamera();
                return true;
            }

            // The candidate list is built from where the party stands, then reused by every probe of
            // this move — including the whole pivot sweep (the original rebuilds it once per frame).
            _collision.BuildCandidates(_session.PositionX, _session.PositionY, DetailLevel);

            int savedX = _session.PositionX;
            int savedY = _session.PositionY;
            int savedEye = _eyeZ;

            bool open = _collision.ProbeWalkable(savedX, savedY, probeHeading, step,
                out int crossingKind, out int groundZ);
            // Enhanced free look owns the heading, so a glancing block cannot pivot (TASK-1020).
            // It slides instead: the step goes the way the sweep opened and the view stays put.
            // Without it an off-centre party could never reach a doorway's 100-unit floor in
            // small glide steps and was shut in for good (forum p114, TASK-1156). Rotation keeps
            // the view's yaw on purpose: the hotspot pass reads it only as the camera (arena layout,
            // actor placement), and triggers fire on the position's rect, not on a heading.
            if (!open && forward && _glideStepping && FreeHeading?.Invoke() == true
                && TrySweepAlternativeHeading(heading, step, out ushort slide, MaxSlideAngle)) {
                probeHeading = slide;
                open = _collision.ProbeWalkable(savedX, savedY, probeHeading, step,
                    out crossingKind, out groundZ);
            }

            if (open) {
                var (dx, dy) = MovementMath.StepDelta(probeHeading, step);
                _session.PositionX = savedX + dx;
                _session.PositionY = savedY + dy;
                SetEyeHeight(groundZ);

                if (RunHotspotPass(() => {
                        // Something scripted fired: the encounter happens where the party was
                        // standing, so the completed step is rolled back. The move still counted as
                        // an action (charged by RunHotspotPass, or by whoever held the step).
                        _session.PositionX = savedX;
                        _session.PositionY = savedY;
                        _eyeZ = savedEye;
                        _session.PositionZ = savedEye;
                        SyncCamera();
                    })) {
                    // Recorded only on a step that STANDS. A rolled-back step (below) never
                    // happened, so the crossing it probed must not drop the party from a tile they
                    // were pushed off.
                    _pendingCrossingKind = crossingKind;
                    // A step onto a pit costs no time: the descent sets bCombatExitRequest and the
                    // world loop then skips AdvanceGameTimeAndHourlyUpkeep for it (MainGameLoop @0x6c1da; TASK-1112).
                    _uncharged = PitDescent.Triggers(crossingKind, ZoneKind);
                    AdvanceClockForStep(stepStands: true, size);
                    _uncharged = false;
                    SyncCamera();
                    return true;
                }

                return false;
            }

            // Not under Enhanced free look while gliding (TASK-1020): the mouse owns the heading there, and
            // the sweep's new heading, retried every glide step, bounced the party off the wall along it.
            if (forward && !(_glideStepping && FreeHeading?.Invoke() == true)
                && TrySweepAlternativeHeading(heading, step, out ushort target)) {
                // Rotational wall-sliding: the party turns to follow the obstruction and never
                // translates along it — the blocked step still costs you the step. The correction is
                // the minimum that clears, so the resulting heading is generally OFF the turn-stride
                // lattice (see the note on TrySweepAlternativeHeading).
                BeginSwing();
                _session.Rotation = unchecked((short)target);
                // The pivot is still the step for the world: the original returns 1 here and the
                // loop advances the clock and steps every roamer (MainGameLoop @0x6c1da). No cell
                // tick — the party stands where it was (TASK-1018).
                AdvanceClockForStep(stepStands: false, size);
                SyncCamera();
                return false;
            }

            Bump();
            return false;
        }

        /// <summary>The refused step's sound. A glide retries a refused step at the walk's cadence, about
        /// 17 times a second, so held against a wall it sounds once per hold (TASK-1020).</summary>
        private void Bump() {
            if (_glideStepping) {
                if (_glideBumped) {
                    return;
                }
                _glideBumped = true;
            }
            _playSfx?.Invoke(BumpSoundId);
        }

        /// <summary>
        /// One world-loop iteration: fires a pit fall recorded by the previous step.
        /// </summary>
        /// <returns>True on the frame a fall STARTS — not while one is running.</returns>
        /// <remarks>
        /// <b>A frame late, on purpose.</b> The original reads the crossing kind recorded on the
        /// PREVIOUS iteration, so the step onto the pit renders before the floor gives way. Doing it
        /// inside the step would teleport the party out of a tile they were never seen to enter.
        ///
        /// <para>Called every frame from the in-game screen, beside the ambient tick — the same
        /// place the original's world loop does it. Cheap: one integer compare when nothing is
        /// pending.</para>
        /// </remarks>
        public bool TickPendingDescent() {
            TickTurnSwing();
            TickNearTilt(Time.deltaTime);
            if (IsFalling) {
                // A fall already under way owns the frame. The crossing kind is deliberately NOT
                // consumed here — nothing can step while falling, so there is nothing to consume.
                TickDescent();
                return false;
            }

            int kind = _pendingCrossingKind;
            _pendingCrossingKind = -1;
            if (!PitDescent.Triggers(kind, ZoneKind)) {
                return false;
            }
            Fall();
            return true;
        }

        /// <summary>
        /// Put the party at a world position outright, and bring the camera with them.
        /// </summary>
        /// <remarks>
        /// <b>The camera is why this lives here.</b> <c>SyncCamera</c> is private and knows the eye
        /// height and the ground scan; a caller that set <c>PositionX/Y</c> on the session by itself
        /// would move the party and leave the view behind. <see cref="Fall"/> does exactly this pair
        /// internally, which is the precedent — this is that pair made reachable.
        ///
        /// <para><b>A placement, not a step.</b> Nothing here scans for blockers or spends a move:
        /// the callers are the ones that have already decided the party goes somewhere — a pit
        /// crossing that was offered and accepted, and whatever follows it. A stepped version
        /// belongs beside <see cref="MoveForward"/>, not here.</para>
        /// </remarks>
        public void PlaceAt(int x, int y) {
            StopGlide();
            _session.PositionX = x;
            _session.PositionY = y;
            SyncCamera();
        }


        // ---------------------------------------------------------------- Enhanced continuous walking

        /// <summary>The most glide steps one frame may take; a longer hitch drops the distance.</summary>
        private const int MaxGlideStepsPerFrame = 8;

        // Set by a hotspot pass that dispatched something: the frame's remaining glide steps wait.
        private bool _burstEnded;

        /// <summary>
        /// A step's hotspot pass dispatched something (a fight, a dialog, a sound): a long frame takes no
        /// further glide step after it, and its distance carries to the next frame. The original runs one
        /// move per world-loop iteration and the dispatch inside it (MainGameLoop @0x6c1da); a slow PC's frame
        /// paying for several Small steps re-ran an ambush that lets its step stand before the fight was up
        /// (TASK-1241: at 15 fps the ambush line twice and a second CombatRuntime.Enter).
        /// </summary>
        public void EndStepBurst() => _burstEnded = true;

        /// <summary>The longest frame a glide advances by.</summary>
        private const float MaxGlideFrameSeconds = 0.1f;

        // Where the camera glides from (the step point the party left), and how far along it is:
        // 1 = the camera is on the party's position.
        private int _glideFromX, _glideFromY, _glideFromEye;
        private float _glideT = 1f;
        private float _glideRetrySeconds;
        private bool _glideStepping;
        private bool _glideBumped;
        private int _glideFrame = -2;

        /// <summary>The camera is between two step points, still catching up with the party.</summary>
        public bool IsGliding => _glideT < 1f;

        /// <summary>Glide steps in one preference step: 1 at Small, 2 at Medium, 4 at Large.</summary>
        public int GlideStepsPerStep => System.Math.Max(1,
            _movement.StepDistanceFor(_preferences.Current.StepSize) / System.Math.Max(1, _movement.StepDistanceFor(StepSize.Small)));

        /// <summary>
        /// Enhanced continuous walking (TASK-966): moves the party in the original's Small steps, back
        /// to back while <paramref name="direction"/> is held, and glides the camera between them.
        /// </summary>
        /// <param name="direction">+1 forward, -1 backward, 0 to only let the camera finish its glide.</param>
        /// <param name="deltaSeconds">Seconds since the last call.</param>
        /// <param name="stepsPerSecond">Preference steps a second — the original's held-walk cadence,
        /// so the ground speed is its held walk at the player's step size.</param>
        /// <returns>Glide steps taken this call.</returns>
        /// <remarks>
        /// <b>Every rule stays the original's Small-step rule</b>: each glide step is
        /// <see cref="Step"/> at <see cref="StepSize.Small"/> — the walkability probe, the pivot, the
        /// bump, the hotspot pass and its roll-back, the crossing kind, road-follow — and costs its
        /// share of the preference step's time (<see cref="AdvanceClockForStep"/>). Only the camera is
        /// continuous: the party's position is always a real step point, so a save mid-glide stores
        /// one, and a refused step or a trigger stops the party on the last point it reached.
        /// </remarks>
        public int Glide(int direction, float deltaSeconds, float stepsPerSecond) {
            if (CameraIsAnimating) {
                StopGlide();
                return 0;
            }
            // A hitch costs distance rather than replaying it as a jump.
            deltaSeconds = System.Math.Min(deltaSeconds, MaxGlideFrameSeconds);
            float glideStepsPerSecond = stepsPerSecond * GlideStepsPerStep;
            if (direction != 0) {
                // A frame without a held glide ends the hold: the next one may bump again.
                int frame = Time.frameCount;
                if (frame - _glideFrame > 1) {
                    _glideBumped = false;
                }
                _glideFrame = frame;
            }
            _glideRetrySeconds -= deltaSeconds;
            float t = _glideT + deltaSeconds * glideStepsPerSecond;
            if (t < 1f) {
                _glideT = t;
                SyncCamera();
                return 0;
            }
            float carry = t - 1f;
            _glideT = 1f;
            int taken = 0;
            _burstEnded = false;
            while (direction != 0 && _held == null && _glideRetrySeconds <= 0f && taken < MaxGlideStepsPerFrame) {
                int fromX = _session.PositionX;
                int fromY = _session.PositionY;
                int fromEye = _eyeZ;
                _glideStepping = true;   // a gate holding this step sees the glide still to come
                bool stood;
                try {
                    stood = Step(direction > 0, StepSize.Small);
                } finally {
                    _glideStepping = false;
                }
                if (!stood) {
                    if (_held != null) {
                        // A gate holds the step with the party on its point (TASK-977): the camera
                        // glides there like any step, and the gate asks once it has arrived.
                        (_glideFromX, _glideFromY, _glideFromEye) = (fromX, fromY, fromEye);
                        _glideT = System.Math.Min(carry, 0.999f);
                        break;
                    }
                    // Blocked, pivoted or turned back by a trigger: stay on the last point, and try
                    // again at the held walk's cadence rather than every frame.
                    _glideRetrySeconds = 1f / glideStepsPerSecond;
                    break;
                }
                taken++;
                _glideBumped = false;
                (_glideFromX, _glideFromY, _glideFromEye) = (fromX, fromY, fromEye);
                if (carry < 1f || CameraIsAnimating || _burstEnded
                    || PitDescent.Triggers(_pendingCrossingKind, ZoneKind)) {
                    // A crossing waits for the next frame's descent check, as in Classic.
                    _glideT = System.Math.Min(carry, 0.999f);
                    break;
                }
                carry -= 1f;
            }
            SyncCamera();
            return taken;
        }

        /// <summary>Puts the camera on the party's position, ending any glide.</summary>
        public void StopGlide() {
            if (_glideT >= 1f) {
                return;
            }
            _glideT = 1f;
            SyncCamera();
        }

        // ---------------------------------------------------------------- the rope swing

        /// <summary>
        /// Walks the party to the rope's start point and swings them across —
        /// <c>handle_Pit</c>'s two loops (@0x79c63).
        /// </summary>
        /// <param name="crossingAxisIsY">True when the swing travels along Y.</param>
        /// <param name="pitX">The pit entity's position, which the party is snapped onto.</param>
        /// <param name="pitY"><inheritdoc cref="SwingAcrossAsync" path="/param[@name='pitX']"/></param>
        /// <param name="startAcross">The near lip: the pit's crossing coordinate ± the span.</param>
        /// <param name="landingAcross">The far lip.</param>
        /// <remarks>
        /// <b>It is TWO loops, not one, and they differ in more than length.</b> The first walks the
        /// party from wherever they clicked to the near lip on flat ground and stops within half a
        /// step of it; the second crosses in exact increments and writes the sagged height. Folding
        /// them into one would either sag the approach or lose the exact landing.
        ///
        /// <para><b>The lateral coordinate is snapped onto the pit's own line before either.</b> The
        /// party may be up to <c>LateralBand</c> off-centre when they click — the offer only
        /// requires them to be beside the hook — and the original assigns the pit's coordinate
        /// outright. Leaving the party's own puts them down parallel to the rope rather than on it.
        /// </para>
        ///
        /// <para><b>The sag is an ABSOLUTE eye height, not an offset</b>, and outside the band
        /// <see cref="PitRopeCrossing.SagHeightAt"/> answers a sentinel rather than a height — hence
        /// <see cref="PitRopeCrossing.IsSagging"/> guarding every read. The dip goes below zero at
        /// the centre; the party really does hang under the lip.</para>
        /// </remarks>
        public async Cysharp.Threading.Tasks.UniTask SwingAcrossAsync(bool crossingAxisIsY,
            int pitX, int pitY, int startAcross, int landingAcross) {
            StopGlide();
            IsCrossing = true;
            try {
                int savedEye = _eyeZ;
                _session.Rotation = unchecked((short)PitRopeCrossing.CrossingHeading(
                    crossingAxisIsY, startAcross, landingAcross));

                if (crossingAxisIsY) {
                    _session.PositionX = pitX;
                } else {
                    _session.PositionY = pitY;
                }
                SyncCamera();

                // The approach: flat, and it stops within half a step rather than landing exactly —
                // the party's start is wherever they were standing, not on the lattice.
                await StepAlongAsync(crossingAxisIsY, startAcross,
                    PitRopeCrossing.StepUnits / 2, _ => savedEye);
                SetAcross(crossingAxisIsY, startAcross);
                SyncCamera();

                // The crossing: exact, because it runs from one lip to the other in whole steps.
                int pitAcross = crossingAxisIsY ? pitY : pitX;
                var cued = false;
                await StepAlongAsync(crossingAxisIsY, landingAcross, 0, across => {
                    int d = across - pitAcross;
                    if (!PitRopeCrossing.IsSagging(d)) {
                        return savedEye;
                    }
                    if (!cued && PitRopeCrossing.PlaysSwingSound(d)) {
                        _playSfx?.Invoke(PitRopeCrossing.SwingSoundId);
                        cued = true;
                    }
                    return PitRopeCrossing.SagHeightAt(d);
                });

                // CheckAndLoadNewTile: the party is somewhere new, so the candidate list and
                // the ground under them are both stale.
                if (_collision != null) {
                    _collision.BuildCandidates(_session.PositionX, _session.PositionY, DetailLevel);
                    if (_collision.TryScan(_session.PositionX, _session.PositionY,
                            out _, out int groundZ)) {
                        SetEyeHeight(groundZ);
                    }
                }
                SyncCamera();
            } finally {
                IsCrossing = false;
            }
        }

        private int Across(bool crossingAxisIsY) =>
            crossingAxisIsY ? _session.PositionY : _session.PositionX;

        private void SetAcross(bool crossingAxisIsY, int value) {
            if (crossingAxisIsY) {
                _session.PositionY = value;
            } else {
                _session.PositionX = value;
            }
        }

        /// <summary>
        /// Steps the crossing coordinate toward <paramref name="target"/>, one frame per step.
        /// </summary>
        /// <param name="tolerance">How close counts as arrived. Zero means exactly.</param>
        /// <param name="eyeAt">The eye height for a given crossing coordinate.</param>
        /// <remarks>
        /// The step count is computed up front rather than looped on a distance test: the crossing
        /// runs on an exact lattice and the approach does not, and a <c>while</c> over the second
        /// would spin for ever on a target it can never reach exactly.
        /// </remarks>
        private async Cysharp.Threading.Tasks.UniTask StepAlongAsync(bool crossingAxisIsY,
            int target, int tolerance, System.Func<int, int> eyeAt) {
            int distance = System.Math.Abs(target - Across(crossingAxisIsY));
            if (distance <= tolerance) {
                return;
            }

            int step = target > Across(crossingAxisIsY)
                ? PitRopeCrossing.StepUnits
                : -PitRopeCrossing.StepUnits;
            int frames = (distance - tolerance + PitRopeCrossing.StepUnits - 1)
                         / PitRopeCrossing.StepUnits;

            for (var i = 0; i < frames; i++) {
                SetAcross(crossingAxisIsY, Across(crossingAxisIsY) + step);
                _eyeZ = eyeAt(Across(crossingAxisIsY));
                _session.PositionZ = _eyeZ;
                SyncCamera();
                await Cysharp.Threading.Tasks.UniTask.Yield();
            }
        }

        /// <summary>The zone kind the pit rule gates on: pits do nothing above ground.</summary>
        private int ZoneKind => _underground
            ? ZoneDefinition.UndergroundZoneLocation
            : -1;

        /// <summary>
        /// Falling in — <c>worldCross_pitDescent</c>.
        /// </summary>
        /// <remarks>
        /// The order is the original's, and it matters that the party effects come FIRST: they
        /// happen whether or not there is anywhere to fall to, because the lookup sits inside the
        /// animation branch and they sit outside it. A pit with no target still leaves the party
        /// near dead where they stand.
        ///
        /// <para><b>The party goes to full Near-death, not to a damage figure</b>, and
        /// <c>PartyDeathState</c> is asserted as 2 rather than left for the stat code to notice:
        /// state 1 makes the map screen play its own dialog, and the pit has already played
        /// <see cref="PitDescent.LandingDialogId"/>.</para>
        ///
        /// <para><b>The drop is animated over <see cref="PitDescent.DescentSteps"/> frames</b>, one
        /// per world-loop iteration, driven by <see cref="TickPendingDescent"/>. The camera moves to
        /// the target's x/y IMMEDIATELY and keeps the pit's eye height; only the height then falls.
        /// That is the original's order — the original game writes the target x/y before the loop
        /// and varies nothing but z inside it.</para>
        ///
        /// <para><b>The landing dialog waits for the last frame</b>, because the original shows it
        /// after the loop. Raising it up front would put a modal over the fall it is describing.</para>
        ///
        /// <para><b>One deviation, recorded because it is deliberate:</b> the original never restores
        /// the camera height — it leaves the eye <c>8 x 0x50</c> below where the pit was and relies
        /// on the world loop exiting (<c>bCombatExitRequest = 2</c>) to make that unobservable. Ours
        /// re-grounds on the last frame, because our camera is in a 3D scene and one left inside
        /// geometry looks broken where a 2D raster did not care.</para>
        /// </remarks>
        private void Fall() {
            StopGlide();
            var conditions = new List<ActorConditions>();
            var pools = new List<(ActorStat Health, ActorStat Stamina)>();
            foreach (byte member in _session.ActivePartyIndices) {
                conditions.Add(_session.ConditionsOf(member));
                ActorStat[] stats = _session.StatsOf(member);
                pools.Add((
                    stats != null ? stats[(int)ActorAttribute.Health] : null,
                    stats != null ? stats[(int)ActorAttribute.Stamina] : null));
            }
            PitDescent.ApplyToParty(conditions, pools);
            _session.PartyDeathState = PitDescent.PartyDeathStateOnFall;

            _playSfx?.Invoke(PitDescent.FallSoundId);

            if (_collision != null && _collision.TryFindDescentTarget(
                    _session.PositionX, _session.PositionY, DetailLevel,
                    out int targetX, out int targetY)) {
                _session.PositionX = targetX;
                _session.PositionY = targetY;
                _collision.BuildCandidates(targetX, targetY, DetailLevel);
                _descentEyeStart = _eyeZ;
                _descentFrame = 0;
                _descentFrames = PitDescent.StepsFor(descendKeyHeld: false);
                ApplyDescentFrame();
                return;
            }

            _showDialog?.Invoke(PitDescent.LandingDialogId);
        }

        /// <summary>Frames of the fall still to render, or zero when nothing is falling.</summary>
        private int _descentFrames;

        private int _descentFrame;

        /// <summary>The eye height the fall started from — the height at the PIT, not the target.</summary>
        private int _descentEyeStart;

        /// <summary>Whether the camera is mid-fall.</summary>
        public bool IsFalling => _descentFrames > 0;

        /// <summary>A step stood on a pit and the next world-loop pass will drop the party.</summary>
        public bool DescentPending => PitDescent.Triggers(_pendingCrossingKind, ZoneKind);

        /// <summary>Whether the party is being swung across a pit.</summary>
        public bool IsCrossing { get; private set; }

        /// <summary>
        /// While true the player cannot move or turn — something is driving the camera.
        /// </summary>
        /// <remarks>
        /// <b>One guard on the two shared entry points rather than a check per caller.</b> The
        /// original shows a busy cursor and runs its descent and swing loops to completion inside
        /// the click, so there is no frame in which input reaches the world; ours animate across
        /// real frames, which re-opens a door the original never had. Both animations end by
        /// re-grounding, so a step taken mid-animation would also fight the height being written.
        /// </remarks>
        private bool CameraIsAnimating => IsFalling || IsCrossing;

        /// <summary>
        /// Puts the camera at the current frame of the fall.
        /// </summary>
        /// <remarks>
        /// <b>Frame 0 is the undropped height, and the last frame is <c>steps - 1</c>.</b> The
        /// original's loop is <c>for (i = 0; i &lt; steps; i++) z = saved_z - i * 0x50</c>, so a
        /// 9-frame fall descends <c>8 x 0x50</c>, not nine. Counting from one drops the party a
        /// step further than the original on every fall.
        /// </remarks>
        private void ApplyDescentFrame() {
            _eyeZ = _descentEyeStart + PitDescent.DropAtStep(_descentFrame);
            _session.PositionZ = _eyeZ;
            SyncCamera();
        }

        /// <summary>
        /// Advances the fall by one frame, and finishes it on the last one.
        /// </summary>
        private void TickDescent() {
            _descentFrame++;
            if (_descentFrame < _descentFrames) {
                ApplyDescentFrame();
                return;
            }

            _descentFrames = 0;
            if (_collision != null && _collision.TryScan(
                    _session.PositionX, _session.PositionY, out _, out int groundZ)) {
                SetEyeHeight(groundZ);
            }
            SyncCamera();
            _showDialog?.Invoke(PitDescent.LandingDialogId);
        }

        /// <summary>
        /// Widest correction the pivot will accept, in BaK angle space: <b>90°</b>, which is the
        /// original's reach.
        /// </summary>
        /// <remarks>
        /// <b>This was 45° (0x2000) and it wedged the party.</b>
        /// <c>TryAlternativeMove</c> runs <c>max_iters = 0x4000 / g_nWorldGridStride</c>
        /// iterations widening by one turn-stride each time, so its widest probe is at exactly
        /// <c>0x4000</c> — ninety degrees, not forty-five. Halving that reach does not merely make
        /// the recovery gentler: it makes it <i>fail</i> wherever the only open heading is more than
        /// 45° off the blocked one, and then nothing turns the party at all.
        ///
        /// <para>Met in play on 2026-09-11 at (1230000, 768000) in zone 3. North and east were open
        /// and west and south were refused, so a party facing west needed a 90° correction; every
        /// probe inside ±45° was blocked, the sweep returned false, and the party sat in the corner
        /// through sixteen waypoints and four retries each — "walked 0" every time, on ground the
        /// original crosses. The comment here used to present 45° as a deliberate reading of
        /// "head-on hits stop you dead"; the original's own bound says otherwise.</para>
        /// </remarks>
        private const int MaxPivotAngle = 0x4000;

        /// <summary>
        /// Number of probes per side across <see cref="MaxPivotAngle"/> — 90, i.e. one per degree,
        /// so the widest correction lands exactly on 90°. This is the granularity of "just enough to
        /// get unstuck"; the original instead widens by the player's turn-stride (5.625° / 11.25° /
        /// 22.5°), which is coarser but keeps the corrected heading on the turn lattice — see the
        /// deviation note on <see cref="TrySweepAlternativeHeading"/>. Only the blocked-forward path
        /// pays for these probes, and only until one side opens.
        /// </summary>
        private const int PivotSteps = 90;

        /// <summary>
        /// The blocked-forward recovery. Widen a clockwise and a counter-clockwise probe together
        /// until one of them opens; the first side to open wins, and the party turns by exactly that
        /// much. If both open at the same angle the obstruction is symmetric about the party's
        /// heading — there is no better side, so the party bumps instead (the original's rule, kept).
        ///
        /// <para><b>Deviation from the original</b> (<c>TryAlternativeMove</c> /
        /// <c>TryAlternativeMove</c> @0x71c06, spec §2.7 — see §10.1 for the rationale). The DOS
        /// version widened by the player's <i>turn-stride</i> (5.625° / 11.25° / 22.5°) out to ±90°,
        /// so a graze could swing the party a full 22.5° and a near-head-on hit could spin it 90°.
        /// This widens by 1°, and — since 2026-09-11 — out to the same ±90°: stopping at 45° left
        /// the party genuinely stuck in a corner, which the original never does. Only the
        /// <i>granularity</i> is a deviation now; the reach matches.</para>
        ///
        /// <para><b>Consequence:</b> the corrected heading is generally <i>not</i> a multiple of the
        /// turn-stride, which the original guaranteed. Turning afterwards steps in stride increments
        /// from wherever the pivot left you, so the party never returns to the lattice by turning.
        /// Nothing implemented today depends on that; road-following (TASK-91) requires exact compass
        /// headings and would simply refuse to travel until the player re-aligns.</para>
        /// </summary>
        /// <summary>
        /// The blocked-forward recovery while TRAVELLING — the <c>nWorldStepPending != 0</c> arm of
        /// <c>TryAlternativeMove</c> (@0x71c06).
        /// </summary>
        /// <remarks>
        /// <b>Two things make this a different sweep from <see cref="TrySweepAlternativeHeading"/>,
        /// and both matter.</b>
        ///
        /// <para>It widens by the player's TURN STRIDE rather than by one degree, so the heading it
        /// lands on is still a compass heading. The walking sweep's 1° granularity is a deliberate
        /// deviation (see its own note) and it is fatal here: travel needs
        /// <see cref="RoadTravel.IsOnLatticeLine"/> to hold, and an off-lattice heading can never
        /// satisfy it — the party would turn once and then be unable to travel at all.</para>
        ///
        /// <para>And it asks about ROAD, not about walkable ground. The original's travel arm calls
        /// <c>checkOffsetMoveCollision</c>, whose test admits only kinds 1 and 2; the walking
        /// arm calls <c>CheckMoveDestination</c> with the full walkable set. Sweeping with
        /// the wrong one turns the party off the road and leaves it stuck on the next press.</para>
        ///
        /// <para>The candidate list is the original's <c>blocked_angles</c> — the headings whose
        /// lattice line the party is standing on — which is exactly what
        /// <see cref="RoadTravel.IsOnLatticeLine"/> answers, so it is asked rather than rebuilt.
        /// <b>Not modelled:</b> the original re-centres the probe origin on the sub-cell
        /// (<c>ToCenteredGamePosition</c>) when the party is off-centre. This probes from
        /// where the party stands, which is what <see cref="TravelStep"/>'s own test does, so the
        /// two agree; a party off the cell centre is a case travel does not produce.</para>
        /// </remarks>
        /// <param name="fork">Set when the sweep stopped because the road went on both ways at once.</param>
        private bool TrySweepRoadHeading(ushort heading, out ushort target, out bool fork) {
            target = heading;
            fork = false;
            int stride = _movement.TurnAngleFor(_preferences.Current.TurnSize);
            if (stride <= 0 || _collision == null) {
                return false;
            }

            // *** THE SWEEP STARTS ON THE TURN LATTICE, NOT FROM WHEREVER THE PIVOT LEFT US. ***
            // `RoadHeadingOpen` demands an EXACT compass heading, and the candidates below are the
            // origin plus whole strides — so an origin that is not itself on the stride lattice can
            // never produce one. The original could not reach such a heading; we can, because the
            // blocked-forward pivot probes by the degree (spec §10.1). Measured 2026-09-13 at
            // (671200, 823200) with the road bending north-east: from heading 0 the press turns the
            // party to 57344 and travel continues, and from 910 — 0.5° off, exactly what one bump
            // leaves behind — the identical press refuses, turns nothing, and no later press ever
            // recovers. Snapping the ORIGIN fixes that without touching the pivot's granularity.
            ushort origin = RoadTravel.SnapToStride(heading, stride);
            if (origin != heading && RoadHeadingOpen(origin)) {
                target = origin;
                return true;
            }

            int maxIterations = MaxPivotAngle / stride;
            int cw = origin, ccw = origin;
            for (int i = 0; i < maxIterations; i++) {
                cw += stride;
                ccw -= stride;
                bool cwOpen = RoadHeadingOpen(unchecked((ushort)cw));
                bool ccwOpen = RoadHeadingOpen(unchecked((ushort)ccw));

                if (cwOpen && ccwOpen) {
                    fork = true;
                    return false;   // symmetric: no better side, so the party bumps
                }
                if (cwOpen) {
                    target = unchecked((ushort)cw);
                    return true;
                }
                if (ccwOpen) {
                    target = unchecked((ushort)ccw);
                    return true;
                }
            }

            return false;
        }

        // *** THE COMPASS TEST IS THE ORIGINAL'S EXACT EQUALITY, AND IT IS LOAD-BEARING. ***
        // The sweep widens by the TURN stride, which is finer than the compass step, so most
        // candidates are not compass headings at all. The original compares each against
        // `blocked_angles`, a list of exact angles (0, ±90, 180, ±45, ±135), so a near-miss matches
        // nothing and the sweep keeps widening. `CompassIndex` TRUNCATES, so without this a heading
        // of 64512 — 354°, very nearly north — passes as index 7 and the party takes a 315°
        // diagonal step. Measured before this line existed: press one turned to -1024 and press two
        // moved +1600/+1600 on a heading that pointed somewhere else entirely.
        private bool RoadHeadingOpen(ushort heading) {
            if (!RoadTravel.IsCompassHeading(heading)
                || !RoadTravel.IsOnLatticeLine(heading, _session.PositionX, _session.PositionY)) {
                return false;
            }
            // The same cell-centre snap the step itself uses — the original's sweep does it too
            // (TryAlternativeMove @0x71c06), and a sweep that probed from a different origin than the step would
            // turn the party onto a heading the very next press then refuses.
            (int px, int py) = RoadTravel.ProbeOrigin(
                _session.PositionX, _session.PositionY, heading);

            return RoadTravel.ProbeAdjacentCell(px, py, heading, IsRoadAt);
        }

        /// <summary>The widest free-look slide: 45°. A steeper opening is a wall met head-on, which bumps.</summary>
        private const int MaxSlideAngle = 0x2000;

        private bool TrySweepAlternativeHeading(ushort heading, int step, out ushort target,
            int maxAngle = MaxPivotAngle) {
            target = heading;

            for (int i = 1; i <= PivotSteps * maxAngle / MaxPivotAngle; i++) {
                int delta = MaxPivotAngle * i / PivotSteps;
                int cw = heading + delta;
                int ccw = heading - delta;

                bool cwOpen = _collision.ProbeWalkable(
                    _session.PositionX, _session.PositionY, unchecked((ushort)cw), step, out _, out _);
                bool ccwOpen = _collision.ProbeWalkable(
                    _session.PositionX, _session.PositionY, unchecked((ushort)ccw), step, out _, out _);

                if (cwOpen && ccwOpen) {
                    return false;
                }
                if (cwOpen) {
                    target = unchecked((ushort)cw);
                    return true;
                }
                if (ccwOpen) {
                    target = unchecked((ushort)ccw);
                    return true;
                }
            }

            return false;
        }

        // ---- Enhanced smooth turning (TASK-999)

        // Angle units still to turn to land on the stride boundary; positive turns the view left (BaK adds).
        private int _turnToGo;
        private float _turnCarry;

        /// <summary>A smooth turn is still under way to its stride boundary.</summary>
        public bool IsTurnGliding => _turnToGo != 0;

        /// <summary>
        /// Enhanced smooth turning: turns the heading continuously at <paramref name="stridesPerSecond"/>
        /// Preferences strides a second — the Classic held repeat's speed — while <paramref name="direction"/>
        /// is held (+1 left, -1 right), and with 0 finishes the stride under way, so the heading still lands
        /// on the turn-size lattice and a tap turns exactly one stride. Reversing mid-stride goes back to
        /// the boundary it left. Like a Classic turn, it is never blocked and costs no time.
        /// </summary>
        public void GlideTurn(int direction, float deltaSeconds, float stridesPerSecond) {
            if (CameraIsAnimating) {
                return;
            }
            int stride = _movement.TurnAngleFor(_preferences.Current.TurnSize);
            if (direction != 0 && System.Math.Sign(_turnToGo) != direction) {
                if (_turnToGo != 0) {
                    _turnCarry = 0;   // a reversal owes nothing to the way it was turning
                }
                _turnToGo += direction * stride;
            }
            float amount = (stride * stridesPerSecond * deltaSeconds) + _turnCarry;
            int units = (int)amount;
            _turnCarry = amount - units;
            int turned = 0;
            while (units > 0 && _turnToGo != 0) {
                int sign = System.Math.Sign(_turnToGo);
                int part = System.Math.Min(units, System.Math.Abs(_turnToGo));
                turned += sign * part;
                _turnToGo -= sign * part;
                units -= part;
                if (_turnToGo == 0 && direction != 0 && units > 0) {
                    _turnToGo = direction * stride;
                }
            }
            if (_turnToGo == 0) {
                _turnCarry = 0;
            }
            if (turned != 0) {
                _swingYaw = null;
                _session.Rotation = unchecked((short)(ushort)((ushort)_session.Rotation + turned));
                SyncCamera();
            }
        }

        private void Turn(bool turnViewLeft) {
            if (CameraIsAnimating) {
                return;
            }

            int angle = _movement.TurnAngleFor(_preferences.Current.TurnSize);
            // A player's own turn snaps in the original too (TurnParty_impl, no render loop).
            _swingYaw = null;
            // BaK's angle space runs opposite to Unity yaw (BakAngleToDegrees negates via
            // 65536-a), so a visual LEFT turn = ADD in BaK angle space — MovementMath.Turn with
            // left:false. Calibrated in-Editor: dot(new-forward, old-camera-right) is negative for
            // a left turn (forward-step alignment was already +1.0 at every heading).
            // Turning is never blocked and never costs time (spec §2.8).
            _session.Rotation = unchecked((short)MovementMath.Turn(
                unchecked((ushort)_session.Rotation), angle, left: !turnViewLeft));
            SyncCamera();
        }

        /// <summary>
        /// Record the party's altitude on the ground it is standing on.
        /// </summary>
        /// <remarks>
        /// <b>This is the PARTY's Z, not the camera's</b>, and the two are not the same thing in
        /// this game — see <see cref="SyncCamera"/>. It follows the ground because the ground is
        /// real: <c>ProximityWorld</c> returns a height whenever the party stands on a model that
        /// contributes one (a bridge, a ramp), and 0 elsewhere.
        /// </remarks>
        private void SetEyeHeight(int groundZ) {
            _eyeZ = _cameraHeightZ + groundZ;
            _session.PositionZ = _eyeZ;
        }

        /// <summary>
        /// The graphics-detail preference as FILTER.DAT's block index — <c>config.levelOfDetail</c>.
        /// </summary>
        /// <remarks>
        /// Public because the RENDER gate needs the same number the collision gate uses. They read
        /// one FILTER.DAT block between them and must read the same one; see
        /// <see cref="WorldEntityVisibility"/>.
        /// </remarks>
        public int DetailLevel => (int)(_preferences?.Current?.DetailLevel ?? GameData.Resources.Config.DetailLevel.High);

        /// <summary>
        /// While true, the walking eye stops writing the camera — something else owns the view.
        /// </summary>
        /// <remarks>
        /// <b>The combat arena is a DIFFERENT camera in the original</b>, and the only reason this
        /// flag exists is that we re-point the one we have instead of keeping two. Without it the
        /// arena pose is overwritten by the next sync, which happens on a great many paths here —
        /// so the fight looked right for a frame and then dropped back to eye level.
        ///
        /// <para>It suspends the WRITE, not the tracking: <see cref="SyncToCamera"/> still restores
        /// the walking pose from the party's real position once the flag clears, so a fight that
        /// moved them lands the eye in the right place.</para>
        /// </remarks>
        public bool CameraSuspended { get; set; }

        /// <summary>
        /// Raised whenever the party's position changes — every path, not only a walked step.
        /// </summary>
        /// <remarks>
        /// <b><see cref="Stepped"/> is not enough for anything that cares WHERE the party is.</b>
        /// It fires for a walked step, and the party also arrives places by being placed: a pit
        /// crossing (<see cref="PlaceAt"/>), a pit fall, a snap, a blocked step's rollback. All of
        /// those write the position and then sync the camera, which is why this hangs off the sync
        /// rather than off any one of them — the camera is already the thing that has to agree with
        /// the party's position, so it is where the list is complete.
        ///
        /// <para>Raised BEFORE the camera guard on purpose: the position has already changed by the
        /// time this runs, and a subscriber that tracks it must not be skipped just because the
        /// arena has suspended the walking eye.</para>
        /// </remarks>
        public Action Relocated;

        private void SyncCamera() {
            Relocated?.Invoke();
            if (_camera == null || CameraSuspended) {
                return;
            }
            // *** THE EYE FOLLOWS THE GROUND, AND THAT IS THE ORIGINAL'S BEHAVIOUR. ***
            // Settled 2026-08-26 after being got wrong twice in the other direction.
            // MoveParty_impl (@0x71902) lets the step routines write the
            // scanned GROUND z into the camera position and then adds the zone default on top:
            //
            //     result = TryMoveStep(&camera.pos, ...);   // pos.z = ground
            //     camera.pos.nWorld_z += g_lZoneDefaultZ;                // + 230
            //
            // which is exactly _cameraHeightZ + groundZ. worldMove_tryStepAlongAxis and
            // worldMove_applyCameraCrossing (run at zone load, after a fight, and on
            // leaving the map) do the same.
            //
            // The ABSOLUTE z in the original's combat_captureArenaBackdrop @0x2210b is real but belongs to a DIFFERENT camera — the
            // combat arena's scratch camera, which only the arena renderer draws through. Two
            // cameras, two rules; see StartData's type doc.
            //
            // Pitch: all three angles go through ConvertRotation's BakAngleToDegrees. The BaK->Unity
            // transform swaps Y<->Z (a reflection), which flips the sense of every rotation axis, not
            // just yaw — so pitch is inverted by the same rule as the play-verified yaw.
            Vector3 at = BakCoordinateConverter.ConvertPosition(_session.PositionX, _session.PositionY, _eyeZ);
            if (_glideT < 1f) {
                // A glide shows the party between the step point it left and the one it is on.
                at = Vector3.Lerp(BakCoordinateConverter.ConvertPosition(_glideFromX, _glideFromY, _glideFromEye),
                    at, _glideT);
            }
            _camera.transform.position = at;
            _camera.transform.rotation = CameraRotation();
        }

        private Quaternion CameraRotation() => BakCoordinateConverter.ConvertRotation(
            unchecked((ushort)(_cameraPitch + LookPitch - Mathf.RoundToInt(_nearTilt * AngleUnitsPerDegree))), 0,
            _swingYaw ?? unchecked((ushort)_session.Rotation));

        /// <summary>The near tilt shown, degrees down (TASK-1056).</summary>
        public float NearTiltDegrees => _nearTilt;

        /// <summary>
        /// The yaw the camera shows while an automatic turn swings round, or null when it shows the
        /// party's heading.
        /// </summary>
        /// <remarks>
        /// <c>HandleMoveEvent</c> (@0x71aae) renders a frame per turn stride until the
        /// heading arrives, for exactly the two automatic turns: the road's bend after a step and the
        /// reorientation after a refused one. A player's own turn snaps (TASK-443).
        /// <para><b>Ceiling:</b> only the camera swings; the party's heading is written at once and
        /// input is not held for the few frames the swing takes, where the original's loop blocks.</para>
        /// </remarks>
        private ushort? _swingYaw;

        // Called just before an automatic turn writes the heading: the swing starts from what is shown.
        private void BeginSwing() {
            _swingYaw ??= unchecked((ushort)_session.Rotation);
        }

        /// <summary>One frame of an automatic turn's swing, paced at the original's frame rate.</summary>
        public void TickTurnSwing() {
            if (_swingYaw is not ushort shown) {
                return;
            }
            _swingYaw = SwingStepFor(shown, unchecked((ushort)_session.Rotation),
                _movement.TurnAngleFor(_preferences.Current.TurnSize), Time.deltaTime);
            SyncCamera();
        }

        /// <summary>
        /// The rate the original's swing loop renders at: one stride per drawn frame
        /// (<c>HandleMoveEvent</c>, @0x71aae). A stride per Unity frame finished a bend
        /// eight times too fast and read as a snap (TASK-1077).
        /// </summary>
        // Measured 2026-11-12 in Spice86 at 3 MIPS (DOSBox's default 3000 cycles): ~2.7 frames a second,
        // a 45-degree bend at the middle stride in ~1.4 s. 10 is our pick: the swing reads as a turn
        // without the slow machine's lag. A faster PC ran the original faster still.
        public const float OriginalFramesPerSecond = 10f;

        /// <summary><see cref="SwingStep"/> for a frame of <paramref name="seconds"/>: the stride scaled
        /// so the swing takes as long as the original's, whatever the display rate.</summary>
        public static ushort? SwingStepFor(ushort shown, ushort target, int stride, float seconds) =>
            SwingStep(shown, target, (int)(stride * OriginalFramesPerSecond * seconds));

        /// <summary>
        /// The next yaw of a swing: one <paramref name="stride"/> the short way round toward
        /// <paramref name="target"/>, or null once within a stride (it lands exactly).
        /// </summary>
        public static ushort? SwingStep(ushort shown, ushort target, int stride) {
            int delta = unchecked((short)(ushort)(target - shown));
            int step = System.Math.Max(1, stride);
            return System.Math.Abs(delta) <= step
                ? (ushort?)null
                : unchecked((ushort)(shown + System.Math.Sign(delta) * step));
        }
    }
}
