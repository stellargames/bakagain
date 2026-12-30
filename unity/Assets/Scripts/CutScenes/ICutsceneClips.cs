namespace BakAgain.CutScenes {
    using Cysharp.Threading.Tasks;
    using System;
    using System.Threading;

    /// <summary>A mod's video clips over a cutscene, as the frame loop sees them.</summary>
    public interface ICutsceneClips : IDisposable {
        /// <summary>Before frame <paramref name="index"/> (from 0) is drawn: ends and starts clips.</summary>
        UniTask BeforeFrameAsync(int index, CancellationToken token);

        /// <summary>How long the frame that started at <paramref name="frameStart"/> lasts; <paramref name="normal"/> when no clip plays over it.</summary>
        double FrameSeconds(double frameStart, double normal);
    }
}
