namespace BakAgain.UI.InputCore {
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// Takes no input while the screen is changing: a fade, a cut, a wipe or a page turn is up.
    /// </summary>
    /// <remarks>
    /// The original's fades are blocking palette ramps that poll nothing, so a click or a key during
    /// one never reaches the screen being left. Here they are frames like any other, and a screen kept
    /// taking clicks while it went: Exit, then Buy/Sell during a store's leave fade, opened the shop
    /// over a location already torn down and left a black screen (issue #6).
    ///
    /// <para>One gate for every path in: the intents (<see cref="InputLayerStack.DispatchIntent"/>),
    /// the adapter's own keys and text, the polled pointer and gameplay reads
    /// (<see cref="SystemInputSource"/>), and UI Toolkit's pointer events, stopped at the panel root.
    /// A button held when the screen uncovers stays swallowed until it is let go, so a release cannot
    /// act on a screen its press never saw.</para>
    ///
    /// <para>Sources are predicates read live, never flags set and cleared: a cover destroyed mid-fade
    /// (a test, Play Mode ending) stops blocking by itself.</para>
    /// </remarks>
    public static class InputGate {
        private static readonly List<(UnityEngine.Object Owner, Func<bool> Covering)> Sources = new();
        private static readonly HashSet<IPanel> GuardedPanels = new();
        private static bool _wasBlocked;

        /// <summary>A screen change is up: nothing takes input.</summary>
        public static bool IsBlocked {
            get {
                for (int i = Sources.Count - 1; i >= 0; i--) {
                    if (Sources[i].Owner == null) {
                        Sources.RemoveAt(i);   // destroyed: Unity's null
                    } else if (Sources[i].Covering()) {
                        return true;
                    }
                }
                return false;
            }
        }

        /// <summary>A pointer button held across a cover, not yet let go.</summary>
        public static bool PointerSwallowed { get; private set; }

        /// <summary>No pointer button state reaches the game.</summary>
        public static bool PointerBlocked => PointerSwallowed || IsBlocked;

        /// <summary>Registers something that covers the screen while <paramref name="covering"/> is true.</summary>
        public static void AddSource(UnityEngine.Object owner, Func<bool> covering) {
            if (owner == null || covering == null) {
                throw new ArgumentNullException(owner == null ? nameof(owner) : nameof(covering));
            }
            Sources.Add((owner, covering));
        }

        /// <summary>Once a frame, before input is read (InputAdapter.Tick).</summary>
        /// <param name="anyPointerHeld">Whether a pointer button is down, read past the gate.</param>
        public static void Tick(bool anyPointerHeld) {
            bool blocked = IsBlocked;
            if (blocked && !_wasBlocked) {
                GuardPanels();
                ReleaseCaptures();
            }
            if (blocked) {
                PointerSwallowed = true;
            } else if (!anyPointerHeld) {
                PointerSwallowed = false;
            }
            _wasBlocked = blocked;
        }

        /// <summary>Forgets the swallow and every source: a fresh game, or a test.</summary>
        public static void Reset() {
            Sources.Clear();
            PointerSwallowed = false;
            _wasBlocked = false;
        }

        // Every pointer event is stopped on its way down from the panel root, so no element sees it.
        // The documents share one panel (one PanelSettings), so this is usually a single panel.
        private static void GuardPanels() {
            foreach (UIDocument document in UnityEngine.Object.FindObjectsByType<UIDocument>()) {
                IPanel panel = document.rootVisualElement?.panel;
                if (panel == null || !GuardedPanels.Add(panel)) {
                    continue;
                }
                VisualElement root = panel.visualTree;
                root.RegisterCallback<PointerDownEvent>(Stop, TrickleDown.TrickleDown);
                root.RegisterCallback<PointerUpEvent>(Stop, TrickleDown.TrickleDown);
                root.RegisterCallback<PointerMoveEvent>(Stop, TrickleDown.TrickleDown);
                root.RegisterCallback<ClickEvent>(Stop, TrickleDown.TrickleDown);
                root.RegisterCallback<WheelEvent>(Stop, TrickleDown.TrickleDown);
                root.RegisterCallback<KeyDownEvent>(StopKey, TrickleDown.TrickleDown);
                root.RegisterCallback<NavigationSubmitEvent>(StopKey, TrickleDown.TrickleDown);
            }
        }

        private static void Stop(EventBase evt) {
            if (PointerBlocked) {
                evt.StopImmediatePropagation();
            }
        }

        private static void StopKey(EventBase evt) {
            if (IsBlocked) {
                evt.StopImmediatePropagation();
            }
        }

        // A button pressed just before the cover holds the pointer: its release during the cover would
        // otherwise be delivered to it, and the click land on the screen being left.
        private static void ReleaseCaptures() {
            foreach (IPanel panel in GuardedPanels) {
                for (int id = 0; id < PointerId.maxPointers; id++) {
                    if (panel.GetCapturingElement(id) is VisualElement capturing) {
                        capturing.ReleasePointer(id);
                    }
                }
            }
        }
    }
}
