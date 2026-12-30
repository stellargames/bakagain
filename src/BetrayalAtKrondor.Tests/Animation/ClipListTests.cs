namespace BetrayalAtKrondor.Tests.Animation;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetrayalAtKrondor.Tests.Content;
using GameData.Resources.Animation;
using GameData.Resources.Animation.FrameCommands;
using Xunit;

/// <summary>A mod's <c>clips.json</c>: what is read and which clips may play.</summary>
public class ClipListTests {
    private const string Example = """
        { "Clips": [
          { "File": "leap.webm", "First": 4,  "Last": 7,  "X": 75, "Y": 66, "Width": 1445, "Height": 606, "FadeIn": 0.07 },
          { "File": "fall.webm", "First": 15, "Last": 18, "X": 75, "Y": 66, "Width": 1445, "Height": 606 } ] }
        """;

    private static List<Frame> Script(int frames) => Enumerable.Range(0, frames).Select(_ => new Frame()).ToList();

    private static List<Frame> ScriptWith(int frame, FrameCommand command) {
        List<Frame> script = Script(20);
        script[frame - 1].Commands.Add(command);
        return script;
    }

    private static ClipEntry Clip(int first = 4, int last = 7, string file = "a.webm") =>
        new() { File = file, First = first, Last = last, X = 75, Y = 66, Width = 1445, Height = 606 };

    private static void Refused(ClipEntry clip, IReadOnlyList<Frame>? script = null) {
        Assert.Empty(ClipList.Usable(new[] { clip }, script ?? Script(20), out IReadOnlyList<string> problems));
        Assert.StartsWith(clip.File ?? "", Assert.Single(problems));
    }

    private static void Used(ClipEntry clip, IReadOnlyList<Frame>? script = null) {
        Assert.Same(clip, Assert.Single(ClipList.Usable(new[] { clip }, script ?? Script(20), out IReadOnlyList<string> problems)));
        Assert.Empty(problems);
    }

    [Fact]
    public void TheDocumentedExampleParses() {
        IReadOnlyList<ClipEntry>? clips = ClipList.Parse(Example, out string? error);
        Assert.Null(error);
        Assert.Equal(new[] { ("leap.webm", 4, 7, 0.07f), ("fall.webm", 15, 18, 0f) }, clips!.Select(c => (c.File, c.First, c.Last, c.FadeIn)));
        Assert.All(clips!, c => Assert.Equal((75, 66, 1445, 606), (c.X, c.Y, c.Width, c.Height)));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"Clips":[null]}""")]
    [InlineData("""{"Clips":[{"First":"x"}]}""")]
    public void BrokenJson_IsAnError(string json) {
        Assert.Null(ClipList.Parse(json, out string? error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void AGoodClipIsUsed() => Used(Clip());

    [Fact]
    public void FramesOutsideTheScript_AreRefused() {
        Refused(Clip(0, 4));
        Refused(Clip(18, 21));
        Refused(Clip(7, 4));
        Used(Clip(20, 20));
    }

    [Fact]
    public void AnOverlap_RefusesTheLaterOne() {
        ClipEntry a = Clip(4, 7), b = Clip(7, 9, "b.webm"), c = Clip(8, 9, "c.webm");
        Assert.Equal(new[] { a }, ClipList.Usable(new[] { b, a }, Script(20), out IReadOnlyList<string> problems));
        Assert.StartsWith("b.webm", Assert.Single(problems));
        Assert.Equal(new[] { a, c }, ClipList.Usable(new[] { c, a }, Script(20), out problems));
        Assert.Empty(problems);
    }

    [Fact]
    public void ATextOrBookAmongTheFrames_IsRefused() {
        Refused(Clip(), ScriptWith(5, new DialogCommand { Dialog16Id = 12, Arg2 = 0 }));
        Refused(Clip(), ScriptWith(5, new DialogCommand { Dialog16Id = 94, Arg2 = 2 }));
        Used(Clip(), ScriptWith(5, new DialogCommand { Dialog16Id = 0, Arg2 = 255 }));
        Used(Clip(), ScriptWith(5, new DialogCommand { Dialog16Id = 0, Arg2 = 3 }));
        Used(Clip(), ScriptWith(5, new DialogCommand { Dialog16Id = -1 }));
    }

    [Fact]
    public void AJumpOrSceneEnd_IsRefused() {
        Refused(Clip(), ScriptWith(7, new GotoFrame()));
        Refused(Clip(), ScriptWith(7, new EndScene()));
        Used(Clip(), ScriptWith(8, new EndScene()));
    }

    [Fact]
    public void ATagIsAllowedOnFirstOnly() {
        List<Frame> script = Script(20);
        script[3].Tag = 2;
        Used(Clip(), script);
        script[4].Tag = 3;
        Refused(Clip(), script);
    }

    [Theory]
    [InlineData("../x.webm")]
    [InlineData("a/x.webm")]
    [InlineData("a\\x.webm")]
    [InlineData("C:x.webm")]
    [InlineData("x.mp4")]
    [InlineData("a\0.webm")]
    [InlineData("a\n.webm")]
    [InlineData("a|b.webm")]
    [InlineData("a<b.webm")]
    [InlineData("a\"b.webm")]
    [InlineData("a?.webm")]
    [InlineData("")]
    [InlineData(null)]
    public void AFileOutsideTheFolder_IsRefused(string? file) => Refused(Clip(file: file!));

    [Fact]
    public void ABoxOffThePage_IsRefused() {
        foreach (Action<ClipEntry> spoil in new Action<ClipEntry>[] {
                     c => c.Width = 0, c => c.Height = -1, c => c.X = 1601 - c.Width, c => c.Y = -1, c => c.Y = 1201 - c.Height,
                     c => c.X = int.MaxValue, c => c.FadeIn = -0.1f, c => c.FadeIn = float.NaN }) {
            ClipEntry clip = Clip();
            spoil(clip);
            Refused(clip);
        }
    }

    [Fact]
    public void TheRealC11Script() {
        string? dir = GeneratedCorpus.FindDir("TTM");
        if (dir == null) {
            return;   // no game data here, as in the other corpus tests
        }
        AnimationResource c11 = System.Text.Json.JsonSerializer.Deserialize<AnimationResource>(File.ReadAllText(Path.Combine(dir, "TTM", "C11.json")))!;
        Used(Clip(4, 7), c11.Frames);
        Used(Clip(15, 18), c11.Frames);
        Refused(Clip(14, 18), c11.Frames);   // a text in 14
        Refused(Clip(11, 13), c11.Frames);   // a jump target on 12
    }
}
