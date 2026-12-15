namespace BakAgain.UI.Navigation {
    using Cysharp.Threading.Tasks;

    /// <summary>
    /// Fades the whole screen out before a transition and back in after it.
    /// </summary>
    /// <remarks>
    /// <b>The original fades whenever a hotspot replaced what was on screen</b> —
    /// <c>g_nSceneReloadPending</c> (MainGameLoop @0x6c1da) and <c>g_nMapReloadPending</c>
    /// (map_runFullMapLoop @0x6d49f). It fades out, repaints the whole frame — background, menu, world view,
    /// compass — and fades back in.
    ///
    /// <para><b>The repaint half is deliberately not ported.</b> Unity redraws every frame; there is
    /// no data reload behind those flags and no cache to invalidate. What remains is the fade, and
    /// the owner decided on 2026-09-03 that the remake has one (TASK-214).</para>
    ///
    /// <para><b>Why this hangs off the navigator rather than the hotspot dispatch.</b> A faithful
    /// fade is out, then change, then in — so the transition has to be awaitable. Both places that
    /// compute "the screen changed" are synchronous (<c>HotspotService.ActivateAtPartyPosition</c>
    /// and <c>SettleEncounter</c>), and a fade started from either would play AFTER the change it is
    /// supposed to cover. <see cref="IScreenNavigator" /> is async throughout and serialises every
    /// transition through one wrapper, so it is the only place the ordering is naturally right.</para>
    /// </remarks>
    public interface IScreenFade {
        /// <summary>Darken to opaque. Completes when the screen is fully covered.</summary>
        UniTask FadeOutAsync();

        /// <summary>Clear back to the game. Completes when nothing is covering it.</summary>
        UniTask FadeInAsync();

        /// <summary>Darken to opaque over <paramref name="seconds"/>, for a transition whose original
        /// ramp is its own rather than the world fade's (TASK-978). Zero is a cut.</summary>
        UniTask FadeOutAsync(float seconds) => FadeOutAsync();

        /// <summary>Clear over <paramref name="seconds"/>; see <see cref="FadeOutAsync(float)"/>.</summary>
        UniTask FadeInAsync(float seconds) => FadeInAsync();

        /// <summary>
        /// Runs <paramref name="change"/> as a CUT: the frame now on screen stays up until the change
        /// completes, and then the new one replaces it at once — no darkening, and no frame of the
        /// change half done.
        /// </summary>
        /// <remarks>
        /// A location's sub-scene change is the one transition that cuts (owner, 2026-10-21; the
        /// original's <c>fadeFlag</c> is 1 only for a town's first scene, the original's GDS_RunScene @0x4de9d).
        /// The default just runs the change, which is what a fade that cannot draw does anyway.
        /// </remarks>
        UniTask CutAsync(System.Func<UniTask> change) => change();

        /// <summary>
        /// Runs <paramref name="change"/> under a still of the frame now on screen, then uncovers the
        /// new frame inside the canonical rect <paramref name="area"/> answers once the change is
        /// done, from its centre outwards, as <c>gfx_WipeStripesFromCenter</c> does (@0x2b330).
        /// The default just runs the change.
        /// </summary>
        UniTask StripeWipeAsync(System.Func<UniTask> change, System.Func<UnityEngine.Rect> area) => change();
    }

    /// <summary>
    /// The no-fade implementation: transitions cut, exactly as they did before.
    /// </summary>
    /// <remarks>
    /// <b>The default, so wiring the seam changed nothing on its own.</b> A screen fade needs a
    /// rendering surface above every panel, which is a separate piece of work; until it exists the
    /// navigator calls this and the game cuts as it always has, rather than the seam being an
    /// invisible half-feature that looks wired.
    /// </remarks>
    public sealed class NullScreenFade : IScreenFade {
        public UniTask FadeOutAsync() => UniTask.CompletedTask;
        public UniTask FadeInAsync() => UniTask.CompletedTask;
    }
}
