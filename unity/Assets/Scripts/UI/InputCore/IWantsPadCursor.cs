namespace BakAgain.UI.InputCore {
    /// <summary>
    /// A screen that is played with the pointer, not by focus (the arena, the cast ring, a location, the full
    /// map): a pad's cursor comes on by itself there (TASK-863). <see cref="MenuLayerHost"/> reads it.
    /// </summary>
    public interface IWantsPadCursor { }
}
