namespace BakAgain.Core {
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using UnityEngine;
    using UnityEngine.Profiling;

    /// <summary>
    /// Launch with <c>-bak-perflog</c> and the player writes one <c>PerfLog:</c> line to Player.log every
    /// 10 s (TASK-1306): frame rate, the worst frame, frames over 50 ms, log lines written, managed and
    /// total memory, and on Linux the CPU time of each engine thread, the CPU clock, the GPU clock and the
    /// hottest sensor.
    /// </summary>
    /// <remarks>
    /// It is for a player who reports the game slowing down over a session. Read across a 20-minute log, the
    /// columns tell the causes apart: a CPU clock that falls while the main thread's share stays flat is the
    /// machine throttling, a main thread that climbs is our per-frame work growing, a memory figure that
    /// climbs is something accumulating, and a log-line count that tracks the slow frames is the logging.
    /// Off unless asked for: it costs about a millisecond every 10 s.
    /// </remarks>
    public sealed class PerfLog : MonoBehaviour {
        internal const string Flag = "-bak-perflog";
        private const float IntervalSeconds = 10f;
        private const float HitchSeconds = 0.05f;

        private static int _logLines;
        private float _start;
        private int _frames, _hitches;
        private float _worst;
        private readonly Dictionary<string, long> _lastTicks = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateIfAsked() {
            if (Application.isEditor || Array.IndexOf(Environment.GetCommandLineArgs(), Flag) < 0) {
                return;
            }
            var go = new GameObject(nameof(PerfLog));
            DontDestroyOnLoad(go);
            go.AddComponent<PerfLog>();
        }

        private void OnEnable() => Application.logMessageReceivedThreaded += Count;
        private void OnDisable() => Application.logMessageReceivedThreaded -= Count;
        private static void Count(string message, string stack, LogType type) => Interlocked.Increment(ref _logLines);

        private void Start() {
            _start = Time.realtimeSinceStartup;
            ThreadShares(1);   // primes the per-thread counters
            Debug.Log($"PerfLog: start; {SystemInfo.processorType} x{SystemInfo.processorCount}, "
                      + $"{SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), "
                      + $"quality {QualitySettings.names[QualitySettings.GetQualityLevel()]}, vSync {QualitySettings.vSyncCount}, "
                      + $"targetFps {Application.targetFrameRate}, window {Screen.width}x{Screen.height}, "
                      + $"refresh {Screen.currentResolution.refreshRateRatio.value:F2} Hz");
        }

        private void Update() {
            _frames++;
            float dt = Time.unscaledDeltaTime;
            if (dt > _worst) _worst = dt;
            if (dt > HitchSeconds) _hitches++;
            float elapsed = Time.realtimeSinceStartup - _start;
            if (elapsed < IntervalSeconds) {
                return;
            }
            var line = new StringBuilder("PerfLog: ");
            line.Append(FormattableString.Invariant($"fps {_frames / elapsed:F1} worst {_worst * 1000:F0}ms hitches {_hitches} "));
            line.Append(FormattableString.Invariant($"logLines {Interlocked.Exchange(ref _logLines, 0)} "));
            line.Append(FormattableString.Invariant($"monoMB {Profiler.GetMonoUsedSizeLong() / 1048576} "));
            line.Append(FormattableString.Invariant($"allocMB {Profiler.GetTotalAllocatedMemoryLong() / 1048576} "));
            line.Append(FormattableString.Invariant($"gcCount {GC.CollectionCount(0)} "));
            line.Append(SystemReadings());
            line.Append(" threads ").Append(ThreadShares(elapsed));
            _start = Time.realtimeSinceStartup;
            _frames = _hitches = 0;
            _worst = 0;
            // Our own line is not counted against the next interval.
            Debug.Log(line.ToString());
            Interlocked.Decrement(ref _logLines);
        }

        /// <summary>CPU clock (mean and max MHz), GPU clock (Intel) or busy % (AMD), hottest sensor. Linux only.</summary>
        private static string SystemReadings() {
            var sb = new StringBuilder();
            try {
                var mhz = new List<long>();
                foreach (string dir in Directory.GetDirectories("/sys/devices/system/cpu", "cpu*")) {
                    long? khz = ReadLong(Path.Combine(dir, "cpufreq", "scaling_cur_freq"));
                    if (khz != null) mhz.Add(khz.Value / 1000);
                }
                if (mhz.Count > 0) sb.Append(FormattableString.Invariant($"cpuMHz {mhz.Average():F0}/{mhz.Max()} "));
                foreach (string card in Directory.GetDirectories("/sys/class/drm", "card?")) {
                    long? act = ReadLong(Path.Combine(card, "gt_act_freq_mhz"));
                    long? max = ReadLong(Path.Combine(card, "gt_max_freq_mhz"));
                    if (act != null) sb.Append(FormattableString.Invariant($"gpuMHz {act}/{max} "));
                    long? busy = ReadLong(Path.Combine(card, "device", "gpu_busy_percent"));
                    if (busy != null) sb.Append(FormattableString.Invariant($"gpuBusy {busy}% "));
                }
                string hottest = null;
                long hottestMilli = long.MinValue;
                foreach (string mon in Directory.GetDirectories("/sys/class/hwmon")) {
                    string name = File.ReadAllText(Path.Combine(mon, "name")).Trim();
                    foreach (string input in Directory.GetFiles(mon, "temp*_input")) {
                        long? milli = ReadLong(input);
                        if (milli > hottestMilli) {
                            hottestMilli = milli.Value;
                            hottest = name;
                        }
                    }
                }
                if (hottest != null) sb.Append(FormattableString.Invariant($"temp {hottestMilli / 1000}C({hottest})"));
            } catch (Exception) {
                // Not Linux, or a sensor that will not read: the frame figures still stand.
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>The five busiest thread names, as % of one core over <paramref name="seconds"/>. Linux only.</summary>
        private string ThreadShares(float seconds) {
            var now = new Dictionary<string, long>();
            try {
                foreach (string task in Directory.GetDirectories("/proc/self/task")) {
                    string name;
                    long ticks;
                    try {
                        name = ThreadGroup(File.ReadAllText(Path.Combine(task, "comm")).Trim());
                        ticks = StatTicks(File.ReadAllText(Path.Combine(task, "stat")));
                    } catch (IOException) {
                        continue;   // the thread ended while we read it
                    }
                    now[name] = now.GetValueOrDefault(name) + ticks;
                }
            } catch (Exception) {
                return "n/a";
            }
            var shares = new List<(string Name, double Pct)>();
            foreach (var (name, ticks) in now) {
                long delta = ticks - _lastTicks.GetValueOrDefault(name);
                // Thread CPU time is in clock ticks of 1/100 s on Linux.
                if (delta > 0) shares.Add((name, delta / (double)seconds));
            }
            _lastTicks.Clear();
            foreach (var kv in now) _lastTicks[kv.Key] = kv.Value;
            return string.Join(" ", shares.OrderByDescending(s => s.Pct).Take(5)
                .Select(s => FormattableString.Invariant($"{s.Name}={s.Pct:F0}%")));
        }

        /// <summary>utime + stime from a <c>/proc/.../stat</c> line; the name field may hold spaces and brackets.</summary>
        internal static long StatTicks(string stat) {
            string[] fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
            // After the name: state is field 3, so utime (14) and stime (15) are at 11 and 12.
            return long.Parse(fields[11], CultureInfo.InvariantCulture) + long.Parse(fields[12], CultureInfo.InvariantCulture);
        }

        /// <summary>"Job.Worker 3" and "Job.Worker 12" are one group: digits and the spaces around them go.</summary>
        internal static string ThreadGroup(string comm) =>
            new string(comm.Where(c => !char.IsDigit(c)).ToArray()).Trim().Replace(' ', '_');

        private static long? ReadLong(string path) =>
            File.Exists(path) && long.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v)
                ? v : null;
    }
}
