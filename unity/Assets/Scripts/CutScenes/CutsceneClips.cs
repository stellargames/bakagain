namespace BakAgain.CutScenes {
    using BakAgain.Book;
    using BakAgain.Core;
    using BakAgain.ResourceManagement;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using UnityEngine;
    using UnityEngine.UI;
    using UnityEngine.Video;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    /// <summary>
    /// A mod's video clips over the frames in which a cutscene moves. The script stays the clock and draws its own pictures
    /// underneath, so a clip that is missing or fails costs the movement, never the scene.
    /// </summary>
    public sealed class CutsceneClips : MonoBehaviour, ICutsceneClips {
        private const int MaxOpen = 2;              // phones limit how many videos can be open at once
        private const double ReadySeconds = 2;      // the scene waits this long for its first clips
        private const double EndSeconds = 0.5;      // the script waits this long for a clip's end
        private const double MeltOutSeconds = 0.08;

        private static readonly ILogger Logger = LogManager.LoggerFactory.CreateLogger(nameof(CutsceneClips));

        private sealed class Clip {
            public ClipEntry Entry;
            public VideoPlayer Player;      // null while not open
            public bool Ready;              // open, and resting on its first picture
            public bool Failed;
        }

        private List<Clip> _clips;          // in frame order
        private string _folder;
        private Material _material;
        private int _oldFrameRate;
        private bool _raisedFrameRate, _disposed;

        private Clip _now;                  // over the frames the script is in
        private Clip _leaving;              // melting out over the next still
        private double _start, _meltStart;
        private int _number;                // the script's frame, from 1
        private int _closedOn = -1;         // the update a player was destroyed in: it is gone after it

        internal RawImage Overlay { get; private set; }

        private static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>
        /// The clips the active mods have for <paramref name="script"/> (<c>C11.TTM</c>), over <paramref name="screen"/>; null
        /// when there are none to play. The first two start loading at once.
        /// </summary>
        public static CutsceneClips Open(string script, IReadOnlyList<Frame> frames, RawImage screen) {
            string list = OverrideResourceLocator.FindClipList(script);
            if (list == null) {
                return null;
            }
            string error;
            IReadOnlyList<ClipEntry> entries = null;
            try {
                entries = ClipList.Parse(File.ReadAllText(list), out error);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                error = e.Message;
            }
            if (entries == null) {
                Logger.LogWarning("{File}: {Error}; the cutscene plays without clips", list, error);
                return null;
            }
            IReadOnlyList<ClipEntry> usable = ClipList.Usable(entries, frames, out IReadOnlyList<string> problems);
            foreach (string problem in problems) {
                Logger.LogWarning("{File}: clip not used, {Problem}", list, problem);
            }
            if (usable.Count == 0) {
                return null;
            }
            var clips = new GameObject(nameof(CutsceneClips)).AddComponent<CutsceneClips>();
            try {
                clips.Begin(Path.GetDirectoryName(list), usable, screen);
                return clips;
            } catch (Exception e) {
                Logger.LogWarning("{File}: {Error}; the cutscene plays without clips", list, e.Message);
                clips.Dispose();
                return null;
            }
        }

        private void Begin(string folder, IReadOnlyList<ClipEntry> entries, RawImage screen) {
            _folder = folder;
            _clips = entries.Select(e => new Clip { Entry = e }).ToList();
            Overlay = new GameObject("CutsceneClip").AddComponent<RawImage>();
            Overlay.transform.SetParent(screen.transform, false);
            Overlay.raycastTarget = false;
            Overlay.enabled = false;
            if (Application.isMobilePlatform) {
                // The game updates 30 times a second there: half of a 60 a second clip.
                _oldFrameRate = Application.targetFrameRate;
                _raisedFrameRate = true;
                Application.targetFrameRate = 60;
            } else {
                // Phones decode in hardware and show the file's own colours.
                Overlay.material = _material = new Material(Shader.Find("Custom/CutScenes/ClipOverlay"));
            }
            OpenNext();
        }

        /// <summary>
        /// Keeps the next two clips from the script's frame on open, round to the first after the last, for scenes that repeat.
        /// One the script has passed without playing it makes room.
        /// </summary>
        private void OpenNext() {
            int next = Math.Max(0, _clips.FindIndex(c => c.Entry.First >= _number));
            List<Clip> wanted = _clips.Skip(next).Concat(_clips.Take(next)).Where(c => !c.Failed).Take(MaxOpen).ToList();
            foreach (Clip passed in _clips.Where(c => c.Player && c != _now && c != _leaving && !wanted.Contains(c))) {
                Close(passed);
            }
            if (Time.frameCount <= _closedOn) {
                return;
            }
            foreach (Clip clip in wanted.Where(c => !c.Player)) {
                if (_clips.Count(c => c.Player) < MaxOpen) {
                    Load(clip);
                }
            }
        }

        private void Load(Clip clip) {
            string file = OverrideResourceLocator.FindIgnoringCase(_folder, "", clip.Entry.File);
            if (file == null) {
                Fail(clip, "the file is missing");
                return;
            }
            VideoPlayer player = clip.Player = gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.isLooping = false;
            player.skipOnDrop = true;
            player.audioOutputMode = VideoAudioOutputMode.None;
            player.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            player.renderMode = VideoRenderMode.APIOnly;
            player.source = VideoSource.Url;
            player.url = file;
            // A player let go in this update may still report.
            player.errorReceived += (p, message) => {
                if (p == clip.Player) {
                    Fail(clip, message);
                }
            };
            // Played to its first picture and held there, so that it starts without a hitch.
            player.sendFrameReadyEvents = true;
            player.frameReady += (p, _) => {
                if (p == clip.Player && !clip.Ready) {
                    p.Pause();
                    p.sendFrameReadyEvents = false;
                    clip.Ready = true;
                }
            };
            player.Play();
        }

        private void Fail(Clip clip, string message) {
            if (clip.Failed) {
                return;
            }
            clip.Failed = true;
            Logger.LogWarning("{File}: {Error}; the cutscene shows its pictures there", Path.Combine(_folder, clip.Entry.File), message);
            if (clip == _now || clip == _leaving) {
                Overlay.enabled = false;
                _now = _leaving = null;
            }
            Close(clip);
        }

        private void Close(Clip clip) {
            Destroy(clip.Player);
            clip.Player = null;
            clip.Ready = false;
            _closedOn = Time.frameCount;
        }

        /// <summary>Completes when the first clips rest on their first picture, or after 2 seconds.</summary>
        public async UniTask ReadyAsync() {
            double giveUp = Now + ReadySeconds;
            while (!_disposed && Now < giveUp && _clips.Any(c => c.Player && !c.Ready)) {
                await UniTask.Yield();
            }
        }

        public async UniTask BeforeFrameAsync(int index, CancellationToken token) {
            _number = index + 1;
            if (_now != null && (_number <= _now.Entry.First || _number > _now.Entry.Last)) {
                double giveUp = Now + EndSeconds;
                while (_now != null && _now.Player.isPlaying && Now < giveUp) {
                    await UniTask.Yield(token);
                }
                StopLeaving();
                _leaving = _now;
                _now = null;
                _meltStart = Now;
            }
            Clip clip = _clips.Find(c => c.Entry.First == _number);
            if (clip == null || clip.Failed) {
                return;
            }
            // A page still turning (a book closed onto this scene) would hide the clip's start.
            while (BookPageCurl.Turning) {
                await UniTask.Yield(token);
            }
            if (!clip.Ready || clip == _leaving) {
                Logger.LogWarning("{File}: not loaded in time; the cutscene shows its pictures there", Path.Combine(_folder, clip.Entry.File));
                return;
            }
            StopLeaving();
            Show(clip);
            // The still stays until the clip covers it; at most this frame's own share of the clip.
            double melted = _start + Math.Min(clip.Entry.FadeIn, clip.Player.length / (clip.Entry.Last - clip.Entry.First + 1));
            while (_now == clip && Now < melted) {
                await UniTask.Yield(token);
            }
        }

        private void Show(Clip clip) {
            ClipEntry e = clip.Entry;
            RectTransform box = Overlay.rectTransform;
            box.anchorMin = new Vector2(e.X / 1600f, 1 - (e.Y + e.Height) / 1200f);
            box.anchorMax = new Vector2((e.X + e.Width) / 1600f, 1 - e.Y / 1200f);
            box.offsetMin = box.offsetMax = Vector2.zero;
            Overlay.texture = clip.Player.texture;
            Overlay.color = new Color(1, 1, 1, e.FadeIn > 0 ? 0 : 1);
            Overlay.enabled = true;
            _now = clip;
            _start = Now;
            clip.Player.Play();
        }

        private void StopLeaving() {
            if (_leaving == null) {
                return;
            }
            Overlay.enabled = false;
            Close(_leaving);
            _leaving = null;
        }

        public double FrameSeconds(double frameStart, double normal) {
            if (_now == null) {
                return normal;
            }
            ClipEntry e = _now.Entry;
            return ClipTiming.FrameSeconds(_start, _now.Player.length, _number - e.First + 1, e.Last - e.First + 1, frameStart);
        }

        private void Update() {
            if (Time.frameCount > _closedOn) {
                OpenNext();
            }
        }

        private void LateUpdate() {
            if (_leaving != null) {
                double alpha = 1 - (Now - _meltStart) / MeltOutSeconds;
                if (alpha > 0) {
                    Overlay.color = new Color(1, 1, 1, (float)alpha);
                } else {
                    StopLeaving();
                }
            } else if (_now != null && _now.Entry.FadeIn > 0) {
                Overlay.color = new Color(1, 1, 1, Mathf.Clamp01((float)(Now - _start) / _now.Entry.FadeIn));
            }
        }

        public void Dispose() {
            if (_disposed) {
                return;
            }
            _disposed = true;
            if (_raisedFrameRate) {
                Application.targetFrameRate = _oldFrameRate;
            }
            _now = _leaving = null;
            // Either may have gone with its scene already, when the game quits.
            if (Overlay) {
                Destroy(Overlay.gameObject);
            }
            if (_material) {
                Destroy(_material);
            }
            if (this) {
                Destroy(gameObject);
            }
        }
    }
}
