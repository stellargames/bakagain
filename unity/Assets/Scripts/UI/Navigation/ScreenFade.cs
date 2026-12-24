namespace BakAgain.UI.Navigation {
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// The world's screen fade — a black cover that darkens before a transition and clears after it.
    /// </summary>
    /// <remarks>
    /// <b>Alpha, not a palette ramp, and that is forced by the port's own architecture.</b> The
    /// original fades by rewriting the VGA DAC (<c>fadeOut</c>, @0x2cd3c); we resolve
    /// indexed colour to RGBA at load time, so there is no live palette to scale. A black overlay is
    /// the equivalent that reaches every pixel — faithful-LOOKING, which is the standing decision for
    /// this port.
    ///
    /// <para><b>The shape comes from the original, the duration from the project's one knob.</b>
    /// <see cref="FadeRamp.WorldFadePaletteWrites" /> is the recovered write count (intensity 63 to
    /// 0 in steps of 2, plus the final black) and <c>CutsceneTiming.FadeDurationSeconds</c> maps
    /// writes onto seconds. That factor is a calibration, not a fact — the original's loop presents
    /// no frame per step, so nothing in the data says how long a fade took. Reusing the existing knob
    /// keeps world and cutscene fades commensurable instead of drifting apart.</para>
    ///
    /// <para><b>It borrows a PanelSettings rather than shipping one.</b> The overlay has to sit above
    /// every panel including the software cursor, so it needs its own document at a higher
    /// sortingOrder — but authoring a new asset for one black rectangle is not worth it. If no
    /// UIDocument exists yet to borrow from, the fade degrades to a CUT: a transition that does not
    /// darken is a cosmetic loss, where throwing would take the screen change with it.</para>
    /// </remarks>
    public sealed class ScreenFade : IScreenFade {
        /// <summary>Above every other document, the cursor included.</summary>
        private const int OverlaySortingOrder = 10000;

        private UIDocument _document;
        private VisualElement _cover;
        private bool _warned;
        private float _opacity;

        /// <summary>
        /// The play session this fade belongs to, captured when the singleton is built.
        /// </summary>
        /// <remarks>
        /// *** CAPTURED, NOT READ LIVE. *** <c>Application.exitCancellationToken</c> is cancelled
        /// on leaving Play Mode and then REPLACED with a fresh one, so a continuation reading it
        /// after the stop sees an uncancelled token. Every world transition awaits this fade, so
        /// refusing here is what stops a pending swap from building the arena and this overlay in
        /// the EDIT scene after Play Mode ends (TASK-858: <c>CombatScreen(Clone)</c> and
        /// <c>BakScreenFade</c> were left behind, and the next boot failed its combat icons).
        /// In a build the token fires only on quit.
        /// </remarks>
        private readonly System.Threading.CancellationToken _session = Application.exitCancellationToken;

        /// <summary>
        /// The cipher's solved path to black, <c>fadeOut(0, 0x100, 4, 0)</c> (UI_RunCipherPuzzle @0x78c60):
        /// 17 DAC writes, each waiting for a vertical retrace and no frame presented between them.
        /// </summary>
        /// <remarks>Measured in Spice86 on t802 (the SPIDER wordlock chest), breakpoints on
        /// <c>fadeOut</c> and <c>clear_screen</c> reading the timer ISR's
        /// counter (<c>Timer2</c>, 305 a second against the wall clock in that session):
        /// 15 ticks, about 0.05 s.</remarks>
        public const float CipherFadeOutSeconds = 0.05f;

        /// <summary>
        /// The inventory screen's fade up from black, <c>fadeIn(0, 0x100, 8, 1)</c>
        /// (inventoryScreen_run @0x546f3): 8 steps, a frame presented after each. Same measurement: 14 ticks.
        /// </summary>
        public const float InventoryFadeInSeconds = 0.05f;

        /// <summary>The town scene's fade, one direction: 17 writes where the world's is 33 (TASK-1110).</summary>
        public static float LocationDurationSeconds =>
            CutScenes.CutsceneTiming.FadeDurationSeconds(FadeRamp.LocationFadePaletteWrites);

        /// <summary>How long one direction of the fade takes.</summary>
        public static float DurationSeconds =>
            CutScenes.CutsceneTiming.FadeDurationSeconds(FadeRamp.WorldFadePaletteWrites);

        public UniTask FadeOutAsync() => RampAsync(1f);

        public UniTask FadeInAsync() => RampAsync(0f);

        /// <inheritdoc/>
        public UniTask FadeOutAsync(float seconds) => RampOverAsync(1f, seconds);

        /// <inheritdoc/>
        public UniTask FadeInAsync(float seconds) => RampOverAsync(0f, seconds);

        /// <summary>
        /// Ramps to <paramref name="to"/> from the current opacity over <paramref name="seconds"/> of
        /// real time, a frame at a time; zero sets it at once (TASK-978).
        /// </summary>
        /// <remarks>
        /// By the clock, not by steps: the original ramps these are taken from last a few frames, and
        /// a per-step wait of at least a frame (<see cref="RampAsync"/>) would stretch them with the
        /// frame rate.
        /// </remarks>
        private async UniTask RampOverAsync(float to, float seconds) {
            _session.ThrowIfCancellationRequested();
            VisualElement cover = Cover();
            if (cover == null) {
                return;   // no surface to draw on — the transition cuts
            }
            float from = _opacity;
            if (seconds > 0f) {
                // The clock starts on the next frame: the change a fade covers (a screen pushed under
                // the black) can make this one long, and the ramp would be spent before it is seen.
                await UniTask.Yield(PlayerLoopTiming.Update, _session);
            }
            float start = Time.realtimeSinceStartup;
            for (float t = 0f; seconds > 0f && t < 1f; t = (Time.realtimeSinceStartup - start) / seconds) {
                _opacity = Mathf.Lerp(from, to, t);
                cover.style.opacity = _opacity;
                await UniTask.Yield(PlayerLoopTiming.Update, _session);
            }
            _opacity = to;
            cover.style.opacity = to;
            cover.style.display = to <= 0f ? DisplayStyle.None : DisplayStyle.Flex;
        }

        /// <summary>
        /// A cut: a still of the frame now on screen covers everything while <paramref name="change"/>
        /// builds the next one, and is dropped in a single frame when it is done.
        /// </summary>
        /// <remarks>
        /// The still is what makes it a cut rather than a sequence of half-built frames — a location's
        /// sub-scene tears its picture down, starts the next animation, builds the hotspots and paints
        /// the description over several frames. Read back at the end of the frame into an sRGB, alpha-
        /// less texture, as <c>BookPageCurl.CaptureAsync</c> does: the screen holds sRGB values, and
        /// <c>ScreenCapture.CaptureScreenshotAsTexture</c>'s texture was drawn visibly washed out.
        /// </remarks>
        public async UniTask CutAsync(System.Func<UniTask> change) {
            _session.ThrowIfCancellationRequested();
            VisualElement cover = Cover();
            Texture2D still = null;
            if (cover != null) {
                await Awaitable.EndOfFrameAsync();
                still = CaptureStill();
                cover.style.backgroundImage = Background.FromTexture2D(still);
                cover.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
                cover.style.opacity = 1f;
                cover.style.display = DisplayStyle.Flex;
                BookSpreadBackdrop.UnderStill = true;
            }
            try {
                await change();
            } finally {
                if (cover != null) {
                    BookSpreadBackdrop.UnderStill = false;
                    cover.style.backgroundImage = StyleKeyword.None;
                    cover.style.opacity = _opacity;
                    cover.style.display = _opacity <= 0f ? DisplayStyle.None : DisplayStyle.Flex;
                    Object.Destroy(still);
                }
            }
        }

        /// <summary>
        /// <c>gfx_WipeStripesFromCenter</c>'s length: 49 strips of w/76 px from the centre of a 294 px
        /// rect, one timer tick each (gfx_WipeStripesFromCenter @0x2b330), at the ~305 Hz tick measured on t802.
        /// </summary>
        public const float StripeWipeSeconds = 49f / 305f;

        /// <summary>
        /// The two pieces of the old frame still covering <paramref name="rect"/> at progress
        /// <paramref name="t"/>: the gap of the new frame opens from the centre to both sides.
        /// </summary>
        public static (Rect left, Rect right) StripeWipePieces(Rect rect, float t) {
            float half = rect.width / 2f;
            float open = half * Mathf.Clamp01(t);
            float width = half - open;
            return (new Rect(rect.x, rect.y, width, rect.height),
                new Rect(rect.x + half + open, rect.y, width, rect.height));
        }

        /// <inheritdoc/>
        public async UniTask StripeWipeAsync(System.Func<UniTask> change, System.Func<Rect> area) {
            _session.ThrowIfCancellationRequested();
            VisualElement cover = Cover();
            if (cover == null) {
                await change();
                return;
            }
            await Awaitable.EndOfFrameAsync();
            Texture2D still = CaptureStill();
            cover.style.backgroundImage = Background.FromTexture2D(still);
            cover.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            cover.style.opacity = 1f;
            cover.style.display = DisplayStyle.Flex;
            BookSpreadBackdrop.UnderStill = true;
            var pieces = new[] { Piece(still), Piece(still) };
            try {
                await change();

                // Outside the rect the two frames are the same; inside, the old one goes from the centre.
                Rect canonicalRect = area();
                Rect panel = cover.layout;
                float scale = Mathf.Min(panel.width / BakAgain.Graphics.Canonical.Width, panel.height / BakAgain.Graphics.Canonical.Height);
                var rect = new Rect(
                    (panel.width - BakAgain.Graphics.Canonical.Width * scale) / 2f + canonicalRect.x * scale,
                    (panel.height - BakAgain.Graphics.Canonical.Height * scale) / 2f + canonicalRect.y * scale,
                    canonicalRect.width * scale, canonicalRect.height * scale);
                BookSpreadBackdrop.UnderStill = false;
                cover.style.backgroundImage = StyleKeyword.None;
                cover.style.backgroundColor = Color.clear;
                foreach (VisualElement piece in pieces) {
                    cover.Add(piece);
                    piece[0].style.width = panel.width;
                    piece[0].style.height = panel.height;
                }
                // The clock starts once the closed wipe has been drawn: the frame that follows the
                // change can be a long one (the camp builds its pieces), and counting it would spend
                // the whole wipe before a single step of it showed.
                (Rect left0, Rect right0) = StripeWipePieces(rect, 0f);
                Place(pieces[0], left0);
                Place(pieces[1], right0);
                await UniTask.Yield();
                float start = Time.realtimeSinceStartup;
                float t;
                do {
                    await UniTask.Yield();
                    t = (Time.realtimeSinceStartup - start) / StripeWipeSeconds;
                    (Rect left, Rect right) = StripeWipePieces(rect, t);
                    Place(pieces[0], left);
                    Place(pieces[1], right);
                } while (t < 1f);
            } finally {
                foreach (VisualElement piece in pieces) {
                    piece.RemoveFromHierarchy();
                }
                BookSpreadBackdrop.UnderStill = false;
                cover.style.backgroundImage = StyleKeyword.None;
                cover.style.backgroundColor = Color.black;
                cover.style.opacity = _opacity;
                cover.style.display = _opacity <= 0f ? DisplayStyle.None : DisplayStyle.Flex;
                Object.Destroy(still);
            }

            // A window onto the still: the clip moves, the picture inside it stays put on screen.
            static VisualElement Piece(Texture2D still) {
                var clip = new VisualElement {
                    pickingMode = PickingMode.Ignore,
                    style = { position = Position.Absolute, overflow = Overflow.Hidden },
                };
                clip.Add(new VisualElement {
                    pickingMode = PickingMode.Ignore,
                    style = {
                        position = Position.Absolute,
                        backgroundImage = Background.FromTexture2D(still),
                        backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100)),
                    },
                });
                return clip;
            }

            static void Place(VisualElement clip, Rect r) {
                clip.style.left = r.x;
                clip.style.top = r.y;
                clip.style.width = r.width;
                clip.style.height = r.height;
                clip[0].style.left = -r.x;
                clip[0].style.top = -r.y;
            }
        }

        /// <summary>The frame on screen now as an opaque sRGB texture; call at the end of a frame.</summary>
        internal static Texture2D CaptureStill() {
            var still = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, mipChain: false, linear: false);
            still.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, recalculateMipMaps: false);
            still.Apply(false);
            return still;
        }

        /// <summary>
        /// Ramps to <paramref name="to"/> from wherever the cover currently is.
        /// </summary>
        /// <remarks>
        /// *** IT RAMPS FROM THE CURRENT OPACITY, NOT FROM ZERO. *** Fades nest: entering the world
        /// darkens, and the <c>ResetTo</c> at the end of that flow darkens again through the
        /// navigator. A version that always started at 0 would snap the cover transparent and ramp
        /// back up — **a flash of the game in the middle of a transition**, which is the one thing a
        /// fade exists to prevent. Already at the target is a no-op, so nesting costs nothing.
        /// </remarks>
        private async UniTask RampAsync(float to) {
            _session.ThrowIfCancellationRequested();   // play has ended: abort the awaiting transition
            float from = _opacity;
            if (Mathf.Approximately(from, to)) {
                VisualElement settled = Cover();
                if (settled != null) {
                    settled.style.display = to <= 0f ? DisplayStyle.None : DisplayStyle.Flex;
                }

                return;
            }

            VisualElement cover = Cover();
            if (cover == null) {
                return;   // no surface to draw on — the transition cuts
            }

            // Stepped rather than continuous, and the step count is the original's write count: the
            // fade is 33 discrete palette writes there, so it is 33 discrete opacities here.
            const int steps = FadeRamp.WorldFadePaletteWrites;
            float perStep = DurationSeconds / steps;
            for (var step = 1; step <= steps; step++) {
                _opacity = Mathf.Lerp(from, to, step / (float)steps);
                cover.style.opacity = _opacity;
                await UniTask.Delay(System.TimeSpan.FromSeconds(perStep), ignoreTimeScale: true,
                    cancellationToken: _session);
            }

            _opacity = to;
            cover.style.opacity = to;
            // Fully clear means out of the way entirely, so nothing of ours is ever composited over
            // the game for the sake of an invisible rectangle.
            cover.style.display = to <= 0f ? DisplayStyle.None : DisplayStyle.Flex;
        }

        /// <summary>
        /// The cover element, creating or re-attaching it as needed.
        /// </summary>
        /// <remarks>
        /// <b>Nothing here latches a failure.</b> An earlier version set an "unavailable" flag the
        /// first time no PanelSettings could be borrowed — and since the fade can be asked for before
        /// any panel exists, one early call disabled the fade for the entire session. A transient
        /// absence must not be permanent: the warning is once, the retry is every time.
        ///
        /// <para>It also re-attaches rather than trusting a stored element, because a UIDocument
        /// replaces its <c>rootVisualElement</c> when it initialises.</para>
        /// </remarks>
        private VisualElement Cover() {
            if (_document == null) {
                PanelSettings borrowed = FindPanelSettings();
                if (borrowed == null) {
                    WarnOnce("no UIDocument to borrow PanelSettings from");
                    return null;   // retried next time; a transition cuts meanwhile
                }

                // Configure BEFORE the document enables: UIDocument builds its root in OnEnable from
                // the panelSettings it has at that moment, so assigning them to an already-live
                // component leaves the root null.
                var host = new GameObject("BakScreenFade");
                host.SetActive(false);
                Object.DontDestroyOnLoad(host);
                _document = host.AddComponent<UIDocument>();
                _document.panelSettings = borrowed;
                _document.sortingOrder = OverlaySortingOrder;
                host.SetActive(true);
                // Up, the cover takes no input of any kind (InputGate); it is display:none otherwise.
                InputCore.InputGate.AddSource(_document,
                    () => _cover != null && _cover.style.display.value == DisplayStyle.Flex);
            }

            VisualElement root = _document.rootVisualElement;
            if (root == null) {
                WarnOnce("the fade document has no root yet");
                return null;
            }

            if (_cover == null || _cover.parent != root) {
                root.pickingMode = PickingMode.Ignore;
                Stretch(root);
                _cover = BuildCover();
                root.Add(_cover);
            }

            _cover.style.display = DisplayStyle.Flex;
            return _cover;
        }

        private void WarnOnce(string why) {
            if (_warned) {
                return;
            }

            _warned = true;
            Debug.LogWarning($"ScreenFade: {why}; transitions cut until it is. See TASK-214.");
        }

        /// <summary>
        /// Makes a code-built document's root fill the panel.
        /// </summary>
        /// <remarks>
        /// *** NOT OPTIONAL. *** A UIDocument with no source UXML lays its root out to its content,
        /// which for one absolutely-positioned child is nothing. Measured before this existed: the
        /// cover resolved to 2133 x <b>0</b> at opacity 1 — an overlay reporting itself fully opaque
        /// while covering no pixels, which a screenshot would not obviously explain.
        /// </remarks>
        private static void Stretch(VisualElement root) {
            root.style.position = Position.Absolute;
            root.style.left = 0;
            root.style.top = 0;
            root.style.right = 0;
            root.style.bottom = 0;
        }

        private static VisualElement BuildCover() =>
            new VisualElement {
                name = "screen-fade",
                // Takes every click while it is up (it is display:none otherwise): the original's fades
                // are blocking palette ramps that poll no input. Click-through, Exit then Buy/Sell during
                // a store's leave fade opened the shop over a location being torn down (issue #6).
                pickingMode = PickingMode.Position,
                style = {
                    position = Position.Absolute,
                    left = 0, top = 0, right = 0, bottom = 0,
                    width = Length.Percent(100),
                    height = Length.Percent(100),
                    backgroundColor = Color.black,
                    opacity = 0f,
                },
            };

        private static PanelSettings FindPanelSettings() {
            UIDocument[] documents = Object.FindObjectsByType<UIDocument>(
                FindObjectsInactive.Include);
            foreach (UIDocument document in documents) {
                if (document.panelSettings != null) {
                    return document.panelSettings;
                }
            }

            return null;
        }
    }
}
