namespace BakAgain.UI.Navigation {
    using Cysharp.Threading.Tasks;

    /// <summary>
    /// The single owner of "which screen is visible": a stack of <see cref="IScreen"/>s. The
    /// navigator makes the ONLY show/hide calls on screens — screens never activate/deactivate
    /// each other (no <c>Open(returnTo)</c>, no cross-screen references). One screen is visible at
    /// a time: every Push hides the current top before showing the new one.
    ///
    /// Operations are serialized (FIFO): a Pop issued while a Push is still showing runs after
    /// it, so the stack can never interleave half-finished transitions.
    ///
    /// See docs/specs/2026-07-12-screen-navigation-architecture-design.md.
    /// </summary>
    public interface IScreenNavigator {
        /// <summary>Clear the stack (hiding everything) and show <paramref name="root"/> —
        /// a flow landing in a configuration (main menu, travel HUD).</summary>
        UniTask ResetTo(IScreen root);

        /// <summary>Hide the current top and show <paramref name="screen"/> on top. The current
        /// top stays on the stack (hidden) and re-shows on the matching <see cref="Pop"/>.</summary>
        /// <remarks>
        /// <b>This completes when the screen is SHOWN, not when it closes.</b> It is the fade,
        /// the stack push and the show — nothing waits for the player. Reading a screen's result
        /// on the line after awaiting it reads it a frame after it appeared, which silently broke
        /// three lock handlers; use <see cref="PushAndWaitAsync"/> when you need the "after".
        /// </remarks>
        UniTask Push(IScreen screen);

        /// <summary>
        /// Show <paramref name="screen"/> and complete once it has left the stack.
        /// </summary>
        /// <remarks>
        /// What callers usually mean by "open this screen": the original's screen calls are
        /// blocking, and the code after them is the code that runs when the player is done. Being
        /// covered is not being done -- the character sheet runs inside the inventory screen's own
        /// loop (inventoryScreen_run @0x546f3) -- so a screen that pushes another over itself does not resume its
        /// opener; a pop, a replace or a clear that takes it off the stack does.
        /// </remarks>
        UniTask PushAndWaitAsync(IScreen screen);

        /// <summary>
        /// Completes once <paramref name="screen"/>, already pushed, has left the stack — the wait half
        /// of <see cref="PushAndWaitAsync"/>, for a caller that pushed it itself.
        /// </summary>
        UniTask WhenOffStackAsync(IScreen screen) =>
            UniTask.WaitUntil(() => !ReferenceEquals(Current, screen));

        /// <summary>Hide the top screen and re-show the one beneath (iff it was hidden).</summary>
        UniTask Pop();

        /// <summary>
        /// Drop the top <paramref name="count"/> screens and show the one beneath them, without
        /// showing any in between — a sub-screen whose result also closes its opener (a save from
        /// the in-game menu returns to the world, TASK-850).
        /// </summary>
        /// <remarks>The default pops one at a time, showing each screen beneath; only a real
        /// navigator skips them.</remarks>
        UniTask Pop(int count) {
            var pops = new UniTask[count];
            for (int i = 0; i < count; i++) {
                pops[i] = Pop();
            }
            return UniTask.WhenAll(pops);
        }

        /// <summary>
        /// <see cref="Push"/> without the screen fade, for a screen that brings its own transition
        /// — the cast screen's split wipe is the original's only transition there (TASK-818). The
        /// screens' own fade-out and fade-in are skipped too, so the swap is a cut (TASK-887).
        /// </summary>
        UniTask PushUnfaded(IScreen screen) => Push(screen);

        /// <summary><see cref="ResetTo"/> without the screen fade: the new base comes up under whatever cover
        /// is on screen, for a caller that lifts it itself (TASK-1178).</summary>
        UniTask ResetToUnfaded(IScreen root) => ResetTo(root);

        /// <summary><see cref="Pop"/> without the screen fade; see <see cref="PushUnfaded"/>.</summary>
        UniTask PopUnfaded() => Pop();

        /// <summary>Hide the top screen, drop it from the stack, and show
        /// <paramref name="screen"/> in its place.</summary>
        UniTask Replace(IScreen screen);

        /// <summary>Hide everything and empty the stack (leaving a configuration).</summary>
        UniTask Clear();

        /// <summary>The top screen, or null when the stack is empty.</summary>
        IScreen Current { get; }
    }
}
