using System.Text.Json;
using GameData.Resources.Animation.FrameCommands;

namespace GameData.Resources.Animation;

/// <summary>One video clip of a mod's <c>Clips/&lt;script&gt;/clips.json</c>: it plays over the frames in which the original moves.</summary>
public sealed class ClipEntry {
    /// <summary>A <c>.webm</c> beside the <c>clips.json</c>.</summary>
    public string File { get; set; } = "";
    /// <summary>The frames it replaces, counted from 1.</summary>
    public int First { get; set; }
    public int Last { get; set; }
    /// <summary>Where it lies on the 1600x1200 page.</summary>
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>Seconds it melts in over the still before it; 0 is a hard cut.</summary>
    public float FadeIn { get; set; }
}

/// <summary>Reads a <c>clips.json</c> and decides which of its clips may play over a script.</summary>
public static class ClipList {
    private const int PageWidth = 1600, PageHeight = 1200;

    private sealed class Document {
        public List<ClipEntry?>? Clips { get; set; }
    }

    /// <summary>Null and one <paramref name="error"/> when the text is not a clips.json.</summary>
    public static IReadOnlyList<ClipEntry>? Parse(string json, out string? error) {
        List<ClipEntry?>? clips;
        try {
            clips = JsonSerializer.Deserialize<Document>(json)?.Clips;
        } catch (JsonException e) {
            error = "not valid: " + e.Message;
            return null;
        }
        if (clips == null || clips.Contains(null)) {
            error = "needs a \"Clips\" list of clips";
            return null;
        }
        error = null;
        return clips!;
    }

    /// <summary>
    /// The clips that may play, in frame order. <paramref name="problems"/> has one line for each refused one, starting
    /// with its <see cref="ClipEntry.File"/>.
    /// </summary>
    public static IReadOnlyList<ClipEntry> Usable(IReadOnlyList<ClipEntry> clips, IReadOnlyList<Frame> frames, out IReadOnlyList<string> problems) {
        var usable = new List<ClipEntry>();
        var refused = new List<string>();
        foreach (ClipEntry clip in clips.OrderBy(c => c.First)) {
            string? problem = Problem(clip, frames);
            if (problem == null && usable.Count > 0 && clip.First <= usable[^1].Last) {
                problem = $"overlaps {usable[^1].File}";
            }
            if (problem == null) usable.Add(clip);
            else refused.Add($"{clip.File}: {problem}");
        }
        problems = refused;
        return usable;
    }

    private static string? Problem(ClipEntry clip, IReadOnlyList<Frame> frames) {
        // A mod's data may not point outside its own folder, nor use a name Windows cannot have.
        if (string.IsNullOrEmpty(clip.File) || clip.File.Any(c => c < ' ' || "/\\:\"<>|*?".Contains(c))
            || !clip.File.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)) {
            return "File must be the name of a .webm in the same folder";
        }
        if (clip.First < 1 || clip.Last < clip.First || clip.Last > frames.Count) {
            return $"frames {clip.First}-{clip.Last} are not in the script (1-{frames.Count})";
        }
        if (clip.X < 0 || clip.Y < 0 || clip.Width < 1 || clip.Height < 1
            || (long)clip.X + clip.Width > PageWidth || (long)clip.Y + clip.Height > PageHeight) {
            return $"its box is not on the {PageWidth}x{PageHeight} page";
        }
        if (!(clip.FadeIn >= 0) || float.IsInfinity(clip.FadeIn)) {
            return "FadeIn must be 0 or more seconds";
        }
        for (int number = clip.First; number <= clip.Last; number++) {
            Frame frame = frames[number - 1];
            if (frame.Tag != null && number > clip.First) {
                return $"the script can jump to frame {number}";
            }
            foreach (FrameCommand command in frame.Commands) {
                switch (command) {
                    case GotoFrame: return $"the script jumps in frame {number}";
                    case EndScene: return $"the scene ends in frame {number}";
                    case DialogCommand d when CutsceneDialogCommand.KindOf(d.Dialog16Id, d.Arg2)
                        is CutsceneDialogCommand.Kind.Display or CutsceneDialogCommand.Kind.OpenBook:
                        return $"a text or book waits in frame {number}";
                }
            }
        }
        return null;
    }
}
