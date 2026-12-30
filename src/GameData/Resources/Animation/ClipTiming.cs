namespace GameData.Resources.Animation;

/// <summary>How long a script frame lasts while a video clip plays over it.</summary>
public static class ClipTiming {
    /// <summary>
    /// Seconds that frame <paramref name="frame"/> of <paramref name="count"/> (from 1) lasts when it starts at
    /// <paramref name="frameStart"/>: until its share of the clip has passed. Counted from the clip's start, so a frame
    /// that starts late is shorter and delays do not add up.
    /// </summary>
    public static double FrameSeconds(double clipStart, double length, int frame, int count, double frameStart) =>
        Math.Max(0, clipStart + length * frame / count - frameStart);
}
