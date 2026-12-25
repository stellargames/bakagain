namespace BakAgain.UI {
    using System.Collections.Generic;
    using System.Linq;
    using UnityEngine;

    /// <summary>
    /// The window as the settings book offers it: full screen or not, and its size (GitHub #7). Not stored
    /// by the game: Unity remembers the last mode and size itself, and a dragged edge changes them too.
    /// </summary>
    public sealed record WindowChoice(bool Full, Vector2Int Size) {
        public static WindowChoice Current => new(Screen.fullScreen, new Vector2Int(Screen.width, Screen.height));

        /// <summary>The size of the screen the window is on.</summary>
        private static Vector2Int Desktop => new(Screen.mainWindowDisplayInfo.width, Screen.mainWindowDisplayInfo.height);

        /// <summary>The sizes to choose from: what the screen offers, its own size, and the window's now.</summary>
        public static IReadOnlyList<Vector2Int> Offered(WindowChoice now) =>
            SizesFrom(Screen.resolutions.Select(r => new Vector2Int(r.width, r.height)).Append(Desktop), now.Size);

        /// <summary>Each size once, smallest first; under 640x480 only when the window is that small now.</summary>
        internal static IReadOnlyList<Vector2Int> SizesFrom(IEnumerable<Vector2Int> offered, Vector2Int now) =>
            offered.Where(s => s.x >= 640 && s.y >= 480).Append(now).Distinct()
                .OrderBy(s => s.x).ThenBy(s => s.y).ToList();

        /// <summary>The other mode: full screen at the screen's own size, which is sharp, or back to the
        /// window the book was <paramref name="opened"/> in (the first start's 1280x720 if in none).</summary>
        public WindowChoice Toggled(WindowChoice opened) =>
            !Full ? new(true, opened.Full ? opened.Size : Desktop)
            : new(false, opened.Full ? new Vector2Int(1280, 720) : opened.Size);

        public void Apply() =>
            Screen.SetResolution(Size.x, Size.y, Full ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);

        public override string ToString() => $"{Size.x} x {Size.y}";
    }
}
