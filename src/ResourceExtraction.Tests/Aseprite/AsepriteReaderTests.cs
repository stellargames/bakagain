namespace ResourceExtraction.Tests.Aseprite;

using System.IO;
using Xunit;
using GameData.Resources.Animation;
using ResourceExtraction.Aseprite;

public class AsepriteReaderTests {
    private static string Fx(string n) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Aseprite", "Fixtures", n));

    [Fact]
    public void HashAndArrayLayoutsReadTheSameFrames() {
        var h = AsepriteReader.Read(Fx("aseprite-hash.json"));
        var a = AsepriteReader.Read(Fx("aseprite-array.json"));
        Assert.Equal(4, h.Frames.Count);
        Assert.Equal(h.Frames, a.Frames);
        Assert.Equal("gnt 2.aseprite", h.Frames[2].Name);
        Assert.Equal("gnt.png", h.Image);
        Assert.Equal(new SheetSize(128, 40), h.Size);
    }

    [Fact]
    public void TagsCarryDirectionAndUserData() {
        var s = AsepriteReader.Read(Fx("aseprite-hash.json"));
        Assert.Equal(PlayDirection.PingPong, s.Tags[0].Direction);
        Assert.Equal("{\"random\":[480,900],\"first\":420}", s.Tags[0].Data);
        Assert.Equal((0, 1), (s.Tags[0].From, s.Tags[0].To));
        Assert.Equal(PlayDirection.Forward, s.Tags[1].Direction);
        Assert.Null(s.Tags[1].Data);
    }

    [Fact]
    public void ASliceKeyAppliesUntilTheNextKey() {
        var keys = AsepriteReader.Read(Fx("aseprite-hash.json")).Slices[0].Keys;
        Assert.Equal(new[] { 0, 3 }, keys.Select(k => k.Frame));
        Assert.Equal((5, 6), keys[0].Pivot);
        Assert.Null(keys[1].Pivot);
        Assert.Equal(new SheetRect(7, 8, 9, 10), keys[1].Bounds);
    }

    [Fact]
    public void TrimmedFramesKeepTheirSourceOffset() {
        var f = AsepriteReader.Read(Fx("aseprite-hash.json")).Frames[0];
        Assert.True(f.Trimmed);
        Assert.Equal(new SheetRect(4, 2, 20, 30), f.SpriteSourceSize);
        Assert.Equal(new SheetSize(32, 40), f.SourceSize);
        Assert.Equal(120, f.DurationMs);
    }

    [Fact]
    public void MissingSlicesAndTagsReadAsEmpty() {
        var s = AsepriteReader.Read(Fx("aseprite-libre.json"));
        Assert.Empty(s.Tags);
        Assert.Empty(s.Slices);
        Assert.Single(s.Frames);
    }

    [Fact]
    public void PingpongReverseMapsToPingPong() {
        var s = AsepriteReader.Read("{\"frames\":[],\"meta\":{\"frameTags\":[{\"name\":\"x\",\"from\":0,\"to\":1,\"direction\":\"pingpong_reverse\"}]}}");
        Assert.Equal(PlayDirection.PingPong, s.Tags[0].Direction);
    }

    private const string OneFrame = "{\"x\":0,\"y\":0,\"w\":1,\"h\":1}";
    private static string WithTag(int from, int to) =>
        "{\"frames\":[{\"filename\":\"a\",\"frame\":" + OneFrame + "}],\"meta\":{\"frameTags\":[{\"name\":\"t\",\"from\":" + from + ",\"to\":" + to + "}]}}";

    [Theory]
    [InlineData(1, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 1)]
    public void BadTagRangesThrowInvalidData(int from, int to) {
        var e = Assert.Throws<InvalidDataException>(() => AsepriteReader.Read(WithTag(from, to)));
        Assert.Contains("'t'", e.Message);
    }

    [Fact]
    public void StringDurationThrowsInvalidData() =>
        Assert.Throws<InvalidDataException>(() => AsepriteReader.Read("{\"frames\":[{\"filename\":\"a\",\"frame\":" + OneFrame + ",\"duration\":\"100\"}]}"));

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"frames\":{\"a\":{}}}")]
    [InlineData("{\"frames\":{\"a\":{\"frame\":{\"x\":0,\"y\":0,\"w\":1,\"h\":1},\"rotated\":true}}}")]
    public void MalformedInputThrowsInvalidData(string json) => Assert.Throws<InvalidDataException>(() => AsepriteReader.Read(json));
}
