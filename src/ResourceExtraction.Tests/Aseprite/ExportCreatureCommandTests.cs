namespace ResourceExtraction.Tests.Aseprite;

using System;
using System.Collections.Generic;
using System.IO;
using ResourceExtractor;
using Xunit;

/// <summary><c>--export-creature</c> on the command line: a bad set or bad data is a message and the usage, not a stack
/// trace, and <c>--rgba</c> may stand anywhere after the command.</summary>
public class ExportCreatureCommandTests {
    private static (int Code, string Out, string Err) Run(string[] args, Func<string, string, string, bool, bool, IReadOnlyList<string>> export) {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = ExportCreatureCommand.Run(args, output, error, export);
        return (code, output.ToString(), error.ToString());
    }

    [Theory]
    [InlineData("--export-creature", "game", "GOB", "out", "--rgba")]
    [InlineData("--export-creature", "--rgba", "game", "GOB", "out")]
    [InlineData("--export-creature", "game", "--rgba", "GOB", "out")]
    public void RgbaStandsAnywhereAfterTheCommand(params string[] args) {
        (string, string, string, bool)? called = null;
        (int code, string output, _) = Run(args, (g, s, o, rgba, _) => {
            called = (g, s, o, rgba);
            return new[] { "out/Creatures/GOB" };
        });
        Assert.Equal(0, code);
        Assert.Equal(("game", "GOB", "out", true), called);
        Assert.Contains("[EXPORT] out/Creatures/GOB", output);
    }

    [Fact]
    public void WithoutRgbaTheSheetIsIndexed() {
        bool? rgba = null;
        Run(new[] { "--export-creature", "game", "GOB", "out" }, (_, _, _, r, _) => {
            rgba = r;
            return Array.Empty<string>();
        });
        Assert.False(rgba);
    }

    [Theory]
    [InlineData(typeof(ArgumentException))]
    [InlineData(typeof(InvalidDataException))]
    [InlineData(typeof(DirectoryNotFoundException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(InvalidOperationException))]
    public void ABadSetOrBadDataIsAMessageAndTheUsage(Type failure) {
        var e = (Exception)Activator.CreateInstance(failure, "No creature is drawn from a set 'XYZ'.")!;
        (int code, _, string error) = Run(new[] { "--export-creature", "game", "XYZ", "out" }, (_, _, _, _, _) => throw e);
        Assert.NotEqual(0, code);
        Assert.Contains("No creature is drawn from a set 'XYZ'.", error);
        Assert.Contains("usage: --export-creature", error);
        Assert.DoesNotContain("   at ", error);
    }

    [Fact]
    public void TooFewArgumentsIsTheUsageAndAFailure() {
        (int code, _, string error) = Run(new[] { "--export-creature", "game", "--rgba" }, (_, _, _, _, _) => throw new InvalidOperationException("not called"));
        Assert.NotEqual(0, code);
        Assert.Contains("usage: --export-creature", error);
    }

    [Fact]
    public void ByReferenceWithRgbaIsAUsageError() {
        (int code, _, string error) = Run(new[] { "--export-creature", "game", "GOB", "out", "--by-reference", "--rgba" },
            (_, _, _, _, _) => throw new InvalidOperationException("not called"));
        Assert.Equal(1, code);
        Assert.Contains("usage: --export-creature", error);
    }

    [Fact]
    public void ByReferenceStandsAnywhereAfterTheCommand() {
        bool? byRef = null;
        Run(new[] { "--export-creature", "--by-reference", "game", "GOB", "out" }, (_, _, _, _, b) => {
            byRef = b;
            return Array.Empty<string>();
        });
        Assert.True(byRef);
    }
}
