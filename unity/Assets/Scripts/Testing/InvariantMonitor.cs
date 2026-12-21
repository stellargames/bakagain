#if UNITY_EDITOR || ENABLE_PROFILER
namespace BakAgain.Testing {
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>
    /// Development builds and the Editor only: watches for a game state that must never LAST, and logs an
    /// error the moment one has (TASK-1237).
    /// </summary>
    /// <remarks>
    /// Players found the bugs this is for: a dialog's song left looping on the road (TASK-1085), the
    /// fight's music back after a fade (TASK-1088), the shop's music after leaving it (TASK-1114), a combat
    /// screen with no fight behind it (TASK-769/1236). Each was a state that is fine for a frame inside a
    /// transition and wrong once it stays, so a rule only reports after its grace has passed with the state
    /// unbroken, and once per episode. The log scan fails on errors, so every drive, play session and build
    /// check now looks for these. Off during test runs (FaithfulOptionsForTheRun), where half-built worlds
    /// are normal; its own tests call <see cref="Evaluate"/>.
    /// </remarks>
    public sealed class InvariantMonitor : MonoBehaviour {
        /// <summary>Set by the test run: a fixture's half-built world is not a broken game.</summary>
        internal static bool Suppressed { get; set; }

        private const float Period = 0.25f;

        internal struct Snapshot {
            public bool InWorld;
            public bool CombatScreenUp;
            public bool FightInProgress;
            public bool ArenaShown;
            public int DialogsPlaying;
            public bool DialogLayerUp;
            public bool TravelIsTop;
            public int CurrentTrack;
            public int ZoneTrack;
            public bool MusicLingering;
            public bool HotspotPassRequested;
            public bool InputBlocked;
            public bool LocationActingUncovered;

            /// <summary>Nothing open over the travel screen, no fight, no dialog.</summary>
            public bool TravelIdle => TravelIsTop && !FightInProgress && !ArenaShown && DialogsPlaying == 0;
        }

        internal sealed class Rule {
            public readonly string Name;
            public readonly float Grace;
            public readonly Func<Snapshot, string> Broken;
            public float Since = -1f;
            public bool Reported;

            public Rule(string name, float grace, Func<Snapshot, string> broken) {
                Name = name;
                Grace = grace;
                Broken = broken;
            }
        }

        internal static Rule[] Rules() => new[] {
            new Rule("combat screen without a fight", 3f, s =>
                s.CombatScreenUp && !s.FightInProgress && !s.ArenaShown
                    ? "the combat screen is up with no fight and no arena (TASK-769)" : null),
            new Rule("dialog counted but not shown", 10f, s =>
                s.DialogsPlaying > 0 && !s.DialogLayerUp
                    ? $"GameSession.DialogsPlaying is {s.DialogsPlaying} with no dialog layer on the input stack" : null),
            // The original's ExecuteDialog @0x494bb and every other overlay put back the track they found, so idle travel
            // ends on the zone's own (the original game zone_load_definition; TASK-1085).
            new Rule("travel music is not the zone's", 15f, s =>
                s.TravelIdle && !s.MusicLingering && s.CurrentTrack != s.ZoneTrack
                    ? $"idle on the travel screen playing track {s.CurrentTrack}, the zone's is {s.ZoneTrack}" : null),
            new Rule("hotspot pass request not consumed", 3f, s =>
                s.TravelIdle && s.HotspotPassRequested
                    ? "GameSession.HotspotPassRequested stays set on the idle travel screen (MainGameLoop @0x6c1da)" : null),
            // A fade, cut, wipe or page turn lasts under a second; a cover that stays takes every input
            // for good (InputGate, issue #6).
            new Rule("input gate stuck", 10f, s =>
                s.InputBlocked ? "InputGate.IsBlocked: a fade cover or page turn is still up" : null),
            // One location action at a time: one that never ends leaves every hotspot dead.
            new Rule("location action never ends", 5f, s =>
                s.LocationActingUncovered
                    ? "LocationScreen is running an action with nothing over the location and no dialog up" : null),
        };

        /// <summary>The messages of the episodes that have just outlasted their grace.</summary>
        internal static List<string> Evaluate(Rule[] rules, Snapshot s, float now) {
            var reports = new List<string>();
            foreach (Rule rule in rules) {
                string broken = s.InWorld ? rule.Broken(s) : null;
                if (broken == null) {
                    rule.Since = -1f;
                    rule.Reported = false;
                    continue;
                }
                if (rule.Since < 0f) {
                    rule.Since = now;
                }
                if (!rule.Reported && now - rule.Since >= rule.Grace) {
                    rule.Reported = true;
                    reports.Add($"[Invariant] {rule.Name}: {broken} for {now - rule.Since:F1} s");
                }
            }
            return reports;
        }

        private readonly Rule[] _rules = Rules();
        private float _next;
        private VContainer.Unity.LifetimeScope _scope;
        private Core.GameSession _session;
        private World.WorldRuntime _world;
        private UI.Combat.CombatMenu _combatMenu;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot() {
            var go = new GameObject(nameof(InvariantMonitor));
            DontDestroyOnLoad(go);
            go.AddComponent<InvariantMonitor>();
        }

        private void Update() {
            if (Suppressed || Time.unscaledTime < _next) {
                return;
            }
            _next = Time.unscaledTime + Period;
            foreach (string report in Evaluate(_rules, Take(), Time.unscaledTime)) {
                Debug.LogError(report);
            }
        }

        private Snapshot Take() {
            if (_scope == null) {
                _scope = FindAnyObjectByType<VContainer.Unity.LifetimeScope>();
                _session = null;
                _world = null;
                if (_scope == null || _scope.Container == null) {
                    return default;
                }
            }
            _session ??= _scope.Container.Resolve(typeof(Core.GameSession)) as Core.GameSession;
            _world ??= _scope.Container.Resolve(typeof(World.WorldRuntime)) as World.WorldRuntime;
            var screen = FindAnyObjectByType<UI.InGame.InGameScreen>();
            if (_session == null || _world == null || screen == null) {
                return default;
            }
            if (_combatMenu == null) {
                _combatMenu = FindAnyObjectByType<UI.Combat.CombatMenu>(FindObjectsInactive.Include);
            }
            UI.InputCore.InputLayerStack stack = UI.InputCore.UiDriver.Stack;
            bool dialogLayer = false;
            if (stack != null) {
                foreach (UI.InputCore.IInputLayer layer in stack.Layers) {
                    dialogLayer |= layer.Id != null && layer.Id.StartsWith("dialog", StringComparison.Ordinal);
                }
            }
            Audio.MidiPlaybackManager midi = Audio.MidiPlaybackManager.Instance;
            var location = FindAnyObjectByType<World.Scenes.LocationScreen>();
            return new Snapshot {
                InWorld = _world.ZoneMusicTrack.HasValue,
                CombatScreenUp = _combatMenu != null && _combatMenu.gameObject.activeInHierarchy,
                FightInProgress = _world.FightInProgress,
                ArenaShown = screen.TravelBlockedByTheArena,
                DialogsPlaying = _session.DialogsPlaying,
                DialogLayerUp = dialogLayer,
                TravelIsTop = stack?.Top is UI.InputCore.TravelLayer,
                CurrentTrack = midi != null ? midi.CurrentTrack : _world.ZoneMusicTrack ?? 0,
                ZoneTrack = _world.ZoneMusicTrack ?? 0,
                MusicLingering = midi != null && midi.LingerTarget.HasValue,
                HotspotPassRequested = _session.HotspotPassRequested,
                InputBlocked = UI.InputCore.InputGate.IsBlocked,
                LocationActingUncovered = location != null && location.IsActing && !dialogLayer
                    && stack?.Top?.Id == location.name,
            };
        }
    }
}
#endif
