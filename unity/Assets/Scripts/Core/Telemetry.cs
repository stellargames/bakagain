namespace BakAgain.Core {
    using System;
    using System.Collections.Generic;
    using GameData;
    using GameData.Resources.GameState;
    using GameData.Resources.Inventory;
    using UnityEngine;
    using VContainer;
    using VContainer.Unity;

    /// <summary>
    /// Launch with <c>-bak-telemetry &lt;file&gt;</c> and the player keeps <c>file</c> up to date with the party's
    /// state as JSON: zone, position, game time, chapter, gold, each member's skills, condition and pack, the
    /// key ring and every event flag that is set. For a player's own companion tool (a map, a hint overlay).
    /// </summary>
    /// <remarks>
    /// Checked once a second and written only when the contents changed, so an idle game writes nothing. Off
    /// unless asked for. The event flags are raw ids: the original game keeps no quest list, only flags.
    /// </remarks>
    public sealed class Telemetry : MonoBehaviour {
        internal const string Flag = "-bak-telemetry";
        private const float IntervalSeconds = 1f;

        private Writer _writer;
        private float _next;
        private GameSession _session;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateIfAsked() {
            string path = PathFrom(Environment.GetCommandLineArgs());
            if (path == null) {
                return;
            }
            var go = new GameObject(nameof(Telemetry));
            DontDestroyOnLoad(go);
            go.AddComponent<Telemetry>()._writer = new Writer(path);
            Debug.Log($"Telemetry: writing {path}");
        }

        internal static string PathFrom(string[] args) {
            int i = Array.IndexOf(args, Flag);
            return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("-") ? args[i + 1] : null;
        }

        private void Update() {
            if (Time.realtimeSinceStartup < _next) {
                return;
            }
            _next = Time.realtimeSinceStartup + IntervalSeconds;
            _session ??= FindSession();
            if (_session == null || _session.ActivePartyIndices == null || _session.ActivePartyIndices.Length == 0) {
                return;   // no game loaded yet
            }
            _writer.Write(_session);
        }

        /// <summary>Writes the snapshot when it changed. A failed write (a tool holding the file open on
        /// Windows, a folder not there yet) is tried again on the next tick, with one warning until it works.</summary>
        internal sealed class Writer {
            private readonly string _path;
            private string _last;
            private bool _warned;

            internal Writer(string path) => _path = path;

            internal void Write(GameSession session) {
                string json = Snapshot(session);
                if (json == _last) {
                    return;
                }
                try {
                    SafeFile.WriteAllText(_path, json);
                    _last = json;
                    _warned = false;
                } catch (Exception e) {
                    if (!_warned) Debug.LogWarning($"Telemetry: cannot write {_path}: {e.Message}");
                    _warned = true;
                }
            }
        }

        private static GameSession FindSession() {
            foreach (LifetimeScope scope in FindObjectsByType<LifetimeScope>()) {
                if (scope.Container != null && scope.Container.TryResolve(out GameSession s)) return s;
            }
            return null;
        }

        internal static string Snapshot(GameSession s) {
            var members = new List<object>();
            foreach (byte member in s.ActivePartyIndices ?? Array.Empty<byte>()) {
                var skills = new Dictionary<string, int>();
                foreach (ActorAttribute a in Enum.GetValues(typeof(ActorAttribute))) {
                    if (a > ActorAttribute.Stealth) continue;   // HealthStaminaCombo is not a stat of its own
                    skills[a.ToString()] = s.PeekEffectiveStat(member, a);
                }
                var conditions = new Dictionary<string, int>();
                GameData.Resources.Character.ActorConditions held = s.ConditionsOf(member);
                foreach (ActorCondition c in Enum.GetValues(typeof(ActorCondition))) {
                    if (held != null && held[c] > 0) conditions[c.ToString()] = held[c];
                }
                members.Add(new Dictionary<string, object> {
                    ["id"] = (int)member,
                    ["name"] = s.PartyActorNames != null && member < s.PartyActorNames.Length ? s.PartyActorNames[member] : null,
                    ["skills"] = skills,
                    ["conditions"] = conditions,
                    ["items"] = Items(s, s.GetActorInventory(member)?.Items),
                });
            }
            return Newtonsoft.Json.JsonConvert.SerializeObject(new Dictionary<string, object> {
                ["zone"] = (int)s.CurrentZone,
                ["x"] = s.PositionX,
                ["y"] = s.PositionY,
                ["heading"] = (int)s.Rotation,
                ["gameTime"] = s.GameTimeIn2Seconds * 2,   // seconds
                ["chapter"] = s.Chapter,
                ["gold"] = s.PartyGold,
                ["party"] = members,
                ["keys"] = Items(s, s.SharedKeysInventory?.Items),
                ["flags"] = SetFlags(s),
            }, Newtonsoft.Json.Formatting.Indented);
        }

        private static List<object> Items(GameSession s, IEnumerable<RuntimeItem> items) {
            var list = new List<object>();
            foreach (RuntimeItem item in items ?? Array.Empty<RuntimeItem>()) {
                list.Add(new Dictionary<string, object> {
                    ["id"] = item.ObjectId,
                    ["name"] = s.ObjectInfo?.GetById(item.ObjectId)?.Name,
                    ["amount"] = item.Variable,
                });
            }
            return list;
        }

        private static List<int> SetFlags(GameSession s) {
            var set = new List<int>();
            for (int id = 0; id < GlobalFlagLayout.LowLimit; id++) {
                if ((s.GetGlobalValue(id) ?? 0) != 0) set.Add(id);
            }
            for (int id = GlobalFlagLayout.HighBase; id <= ushort.MaxValue; id++) {
                if (GlobalFlagLayout.TryHighPosition(id, out _, out _) && (s.GetGlobalValue(id) ?? 0) != 0) set.Add(id);
            }
            return set;
        }
    }
}
